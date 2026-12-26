using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace McProfileStudio;

internal static class AppLog
{
    private static readonly object Gate = new();
    public static string LogRoot => Path.Combine(SettingsStore.Root, "logs");
    public static string CurrentPath => Path.Combine(LogRoot, $"mcprofilestudio-{DateTime.Now:yyyyMMdd}.log");

    public static void Initialize()
    {
        try
        {
            Directory.CreateDirectory(LogRoot);
            foreach (var file in Directory.EnumerateFiles(LogRoot, "*.log"))
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-14)) SettingsStore.DeleteTemporaryFile(file);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void Info(string message) => Write("INFO", message, null);
    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);
    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LogRoot);
                var line = $"{DateTimeOffset.Now:O} [{level}] {Redact(message)}";
                if (exception != null) line += Environment.NewLine + Redact(exception.ToString());
                File.AppendAllText(CurrentPath, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch { }
    }

    public static string Redact(string text)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile)) text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return text;
    }
}

internal static class SecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("McProfileStudio.WebDAV.v1");
    public static string Protect(string value) => string.IsNullOrEmpty(value) ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser));
    public static string Unprotect(string value)
    {
        try { return string.IsNullOrEmpty(value) ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser)); }
        catch { return ""; }
    }
}

internal sealed record WebDavOptions(string Url, string Username, string Password, string RemotePath);
internal sealed record PortableBackupContents(bool HasPackLibrary, bool HasShaderLibrary);

internal static class CloudBackupService
{
    private const string BackupFileName = "mc-profile-studio-settings.zip";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static async Task TestAsync(WebDavOptions options, CancellationToken token)
    {
        using var client = CreateClient(options);
        using var response = await SendPropFindAsync(client, options, BuildUri(options, ""), token);
        if (response.StatusCode is HttpStatusCode.NotFound) throw new InvalidOperationException("远程目录不存在，请先执行上传备份以自动创建。服务器连接正常。");
        EnsureSuccess(response, "连接测试");
    }

    private static async Task<HttpResponseMessage> SendPropFindAsync(HttpClient client, WebDavOptions options, Uri initialUri, CancellationToken token)
    {
        var uri = initialUri;
        for (var redirects = 0; redirects <= 5; redirects++)
        {
            using var request = CreateRequest(options, new HttpMethod("PROPFIND"), uri);
            request.Headers.TryAddWithoutValidation("Depth", "0");
            request.Content = new StringContent("<?xml version=\"1.0\"?><propfind xmlns=\"DAV:\"><prop><resourcetype/></prop></propfind>", Encoding.UTF8, "application/xml");
            var response = await client.SendAsync(request, token);
            if ((int)response.StatusCode is not (301 or 302 or 307 or 308) || response.Headers.Location == null) return response;
            var next = response.Headers.Location.IsAbsoluteUri ? response.Headers.Location : new Uri(uri, response.Headers.Location);
            if (!SameServer(uri, next) || (uri.Scheme == Uri.UriSchemeHttps && next.Scheme != Uri.UriSchemeHttps)) { response.Dispose(); throw new HttpRequestException("WebDAV 返回了跨服务器或 HTTPS 降级重定向，已阻止发送登录凭据。"); }
            response.Dispose(); uri = next;
        }
        throw new HttpRequestException("WebDAV 重定向次数过多。");
    }

    public static async Task UploadAsync(WebDavOptions options, AppSettings settings, CancellationToken token)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"mcps-cloud-{Guid.NewGuid():N}.zip");
        try
        {
            CreatePortableBackup(temp, settings);
            using var client = CreateClient(options);
            await EnsureRemoteFoldersAsync(client, options, token);
            await using var stream = File.OpenRead(temp);
            using var request = CreateRequest(options, HttpMethod.Put, BuildUri(options, BackupFileName));
            request.Content = new StreamContent(stream); request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            using var response = await client.SendAsync(request, token); EnsureSuccess(response, "上传备份");
        }
        finally { try { File.Delete(temp); } catch { } }
    }

    public static async Task<string> DownloadAsync(WebDavOptions options, CancellationToken token)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"mcps-restore-{Guid.NewGuid():N}.zip");
        using var client = CreateClient(options);
        using var request = CreateRequest(options, HttpMethod.Get, BuildUri(options, BackupFileName));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token); EnsureSuccess(response, "下载备份");
        try
        {
            using var transfer = CancellationTokenSource.CreateLinkedTokenSource(token);
            transfer.CancelAfter(TimeSpan.FromMinutes(30));
            await using (var output = new FileStream(temp, FileMode.CreateNew))
                await response.Content.CopyToAsync(output, transfer.Token);
            return temp;
        }
        catch
        {
            SettingsStore.DeleteTemporaryFile(temp);
            throw;
        }
    }

    public static PortableBackupContents InspectContents(string archivePath)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        return new(
            archive.Entries.Any(entry => entry.FullName.StartsWith("libraries/resourcepacks/", StringComparison.OrdinalIgnoreCase) && entry.Name.Length > 0),
            archive.Entries.Any(entry => entry.FullName.StartsWith("libraries/shaderpacks/", StringComparison.OrdinalIgnoreCase) && entry.Name.Length > 0));
    }

    public static string Restore(string archivePath, AppSettings current, string? packLibraryDestination = null, string? shaderLibraryDestination = null)
        => Restore(archivePath, current, packLibraryDestination, shaderLibraryDestination, SettingsStore.Root, SettingsStore.Save);

    internal static string Restore(string archivePath, AppSettings current, string? packLibraryDestination, string? shaderLibraryDestination,
        string settingsRoot, Action<AppSettings> saveSettings)
    {
        var safety = Path.Combine(settingsRoot, $"before-webdav-restore-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip");
        var extract = Path.Combine(Path.GetTempPath(), $"mcps-restore-{Guid.NewGuid():N}"); Directory.CreateDirectory(extract);
        try
        {
            ZipFile.ExtractToDirectory(archivePath, extract);
            var settingsPath = Path.Combine(extract, "settings.json");
            if (!File.Exists(settingsPath)) throw new InvalidDataException("云端文件不是有效的 MC Profile Studio 备份。");
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(extract, "manifest.json")));
            if (manifest.RootElement.GetProperty("app").GetString() != "MC Profile Studio" || manifest.RootElement.GetProperty("schema").GetInt32() != 1)
                throw new InvalidDataException("备份格式或版本不受支持。");
            var restored = SettingsStore.Read(settingsPath);
            restored.CurseForgeApiKey = current.CurseForgeApiKey; restored.GitHubToken = current.GitHubToken;
            restored.WebDavUrl = current.WebDavUrl; restored.WebDavUsername = current.WebDavUsername; restored.WebDavPasswordProtected = current.WebDavPasswordProtected; restored.WebDavRemotePath = current.WebDavRemotePath;
            restored.PackLibrary = string.IsNullOrWhiteSpace(packLibraryDestination) ? current.PackLibrary : packLibraryDestination;
            restored.ShaderLibrary = string.IsNullOrWhiteSpace(shaderLibraryDestination) ? current.ShaderLibrary : shaderLibraryDestination;
            var profiles = Path.Combine(extract, "mod-config-profiles");
            var profileTarget = Path.Combine(settingsRoot, "mod-config-profiles");
            var packLibrary = Path.Combine(extract, "libraries", "resourcepacks");
            var shaderLibrary = Path.Combine(extract, "libraries", "shaderpacks");
            var restorePacks = Directory.Exists(packLibrary) && !string.IsNullOrWhiteSpace(packLibraryDestination);
            var restoreShaders = Directory.Exists(shaderLibrary) && !string.IsNullOrWhiteSpace(shaderLibraryDestination);
            if ((restorePacks && Overlap(restored.PackLibrary, settingsRoot)) ||
                (restoreShaders && Overlap(restored.ShaderLibrary, settingsRoot)) ||
                (restorePacks && restoreShaders && Overlap(restored.PackLibrary, restored.ShaderLibrary)))
                throw new IOException("固定库不能与应用数据目录或另一个恢复目标互相包含。");
            Directory.CreateDirectory(settingsRoot);
            CreatePortableBackup(safety, current, settingsRoot);
            var changes = new RestoreChanges();
            try
            {
                changes.ReplaceProfileDirectory(profiles, profileTarget);
                if (restorePacks) changes.MergeDirectory(packLibrary, restored.PackLibrary);
                if (restoreShaders) changes.MergeDirectory(shaderLibrary, restored.ShaderLibrary);
                saveSettings(restored);
            }
            catch (Exception ex)
            {
                var rollbackErrors = changes.Rollback();
                if (rollbackErrors.Count > 0)
                {
                    AppLog.Error("恢复回滚不完整", new AggregateException(rollbackErrors.Prepend(ex)));
                    throw new IOException($"恢复失败，部分文件无法自动还原。安全备份：{safety}。原文件副本保留在对应目录的 .mcps-restore-* 文件中。", ex);
                }
                throw new IOException($"恢复失败，已回滚本机改动：{ex.Message}", ex);
            }
            changes.Cleanup();
            return safety;
        }
        finally { TryDeleteDirectory(extract); }
    }

    private static bool Overlap(string first, string second)
    {
        var a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(first));
        var b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(second));
        return a.Equals(b, StringComparison.OrdinalIgnoreCase) ||
            a.StartsWith(Path.EndsInDirectorySeparator(b) ? b : b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            b.StartsWith(Path.EndsInDirectorySeparator(a) ? a : a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch (IOException ex) { AppLog.Error("清理备份目录失败", ex); }
        catch (UnauthorizedAccessException ex) { AppLog.Error("清理备份目录失败", ex); }
    }

    private sealed class RestoreChanges
    {
        private readonly Stack<Action> undo = new();
        private readonly List<Action> cleanup = [];

        public void ReplaceProfileDirectory(string source, string target)
        {
            if (Directory.Exists(target))
            {
                EnsureNoLink(target);
                var previous = target + $".mcps-restore-{Guid.NewGuid():N}";
                Directory.Move(target, previous);
                undo.Push(() => Directory.Move(previous, target));
                cleanup.Add(() => TryDeleteDirectory(previous));
            }
            if (Directory.Exists(source)) MergeDirectory(source, target);
        }

        public void MergeDirectory(string source, string target)
        {
            if (!Directory.Exists(target))
            {
                Directory.CreateDirectory(target);
                undo.Push(() => Directory.Delete(target));
            }
            EnsureNoLink(target);
            foreach (var file in Directory.EnumerateFiles(source))
            {
                var destination = Path.Combine(target, Path.GetFileName(file));
                var temporary = destination + $".mcps-restore-{Guid.NewGuid():N}";
                try
                {
                    File.Copy(file, temporary, false);
                    if (File.Exists(destination))
                    {
                        EnsureNoLink(destination);
                        var previous = destination + $".mcps-restore-{Guid.NewGuid():N}";
                        File.Replace(temporary, destination, previous);
                        undo.Push(() => File.Replace(previous, destination, null));
                        cleanup.Add(() => SettingsStore.DeleteTemporaryFile(previous));
                    }
                    else
                    {
                        File.Move(temporary, destination);
                        undo.Push(() => File.Delete(destination));
                    }
                }
                finally { SettingsStore.DeleteTemporaryFile(temporary); }
            }
            foreach (var directory in Directory.EnumerateDirectories(source))
                MergeDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
        }

        private static void EnsureNoLink(string path)
        {
            for (var current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"恢复目标路径包含链接：{current}");
        }

        public List<Exception> Rollback()
        {
            var errors = new List<Exception>();
            while (undo.TryPop(out var revert))
                try { revert(); } catch (Exception ex) { errors.Add(ex); }
            return errors;
        }

        public void Cleanup()
        {
            foreach (var remove in cleanup) remove();
        }
    }

    public static void ExportDiagnostics(string target, AppSettings settings)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"mcps-diagnostics-{Guid.NewGuid():N}"); Directory.CreateDirectory(temp);
        try
        {
            var logs = Path.Combine(temp, "logs"); Directory.CreateDirectory(logs);
            if (Directory.Exists(AppLog.LogRoot)) foreach (var file in Directory.EnumerateFiles(AppLog.LogRoot, "*.log")) File.WriteAllText(Path.Combine(logs, Path.GetFileName(file)), AppLog.Redact(File.ReadAllText(file)), Encoding.UTF8);
            File.WriteAllText(Path.Combine(temp, "environment.txt"), $"MC Profile Studio: {Assembly.GetExecutingAssembly().GetName().Version}\nOS: {RuntimeInformation.OSDescription}\nRuntime: {RuntimeInformation.FrameworkDescription}\nArchitecture: {RuntimeInformation.ProcessArchitecture}\nExported: {DateTimeOffset.Now:O}\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(temp, "settings-sanitized.json"), SanitizedSettingsJson(settings), Encoding.UTF8);
            if (File.Exists(target)) File.Delete(target); ZipFile.CreateFromDirectory(temp, target, CompressionLevel.Optimal, false);
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    private static void CreatePortableBackup(string target, AppSettings settings, string? settingsRoot = null)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"mcps-backup-{Guid.NewGuid():N}"); Directory.CreateDirectory(temp);
        try
        {
            File.WriteAllText(Path.Combine(temp, "settings.json"), SanitizedSettingsJson(settings), Encoding.UTF8);
            File.WriteAllText(Path.Combine(temp, "manifest.json"), JsonSerializer.Serialize(new { schema = 1, app = "MC Profile Studio", createdAt = DateTimeOffset.UtcNow }, JsonOptions), Encoding.UTF8);
            var profiles = Path.Combine(settingsRoot ?? SettingsStore.Root, "mod-config-profiles"); if (Directory.Exists(profiles)) CopyTree(profiles, Path.Combine(temp, "mod-config-profiles"));
            if (settings.IncludeLibrariesInCloudBackup)
            {
                if (Directory.Exists(settings.PackLibrary)) CopyTree(settings.PackLibrary, Path.Combine(temp, "libraries", "resourcepacks"));
                if (Directory.Exists(settings.ShaderLibrary)) CopyTree(settings.ShaderLibrary, Path.Combine(temp, "libraries", "shaderpacks"));
            }
            if (File.Exists(target)) File.Delete(target); ZipFile.CreateFromDirectory(temp, target, CompressionLevel.Optimal, false);
        }
        finally { try { Directory.Delete(temp, true); } catch { } }
    }

    private static string SanitizedSettingsJson(AppSettings settings)
    {
        var node = JsonSerializer.SerializeToNode(settings, JsonOptions)!.AsObject();
        node[nameof(AppSettings.CurseForgeApiKey)] = ""; node[nameof(AppSettings.GitHubToken)] = ""; node[nameof(AppSettings.WebDavPasswordProtected)] = "";
        return node.ToJsonString(JsonOptions);
    }

    private static HttpClient CreateClient(WebDavOptions options)
    {
        Validate(options); return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(45) };
    }
    private static HttpRequestMessage CreateRequest(WebDavOptions options, HttpMethod method, Uri uri)
    {
        var request = new HttpRequestMessage(method, uri); var raw = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.Username}:{options.Password}")); request.Headers.Authorization = new AuthenticationHeaderValue("Basic", raw); return request;
    }
    private static void Validate(WebDavOptions options)
    {
        if (!Uri.TryCreate(options.Url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))) throw new InvalidOperationException("WebDAV 地址必须使用 HTTPS；仅本机服务允许 HTTP。");
        if (string.IsNullOrWhiteSpace(options.Username)) throw new InvalidOperationException("请输入 WebDAV 用户名。");
    }
    private static Uri BuildUri(WebDavOptions options, string file)
    {
        var root = new Uri(options.Url.TrimEnd('/') + "/"); var pieces = options.RemotePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Append(file).Where(x => !string.IsNullOrWhiteSpace(x)).Select(Uri.EscapeDataString); var relative = string.Join('/', pieces); if (string.IsNullOrWhiteSpace(file) && !relative.EndsWith('/')) relative += "/"; return new Uri(root, relative);
    }
    private static bool SameServer(Uri left, Uri right) => left.Scheme.Equals(right.Scheme, StringComparison.OrdinalIgnoreCase) && left.Host.Equals(right.Host, StringComparison.OrdinalIgnoreCase) && left.Port == right.Port;
    private static async Task EnsureRemoteFoldersAsync(HttpClient client, WebDavOptions options, CancellationToken token)
    {
        var current = "";
        foreach (var segment in options.RemotePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            current = string.IsNullOrEmpty(current) ? segment : current + "/" + segment;
            var scoped = options with { RemotePath = current };
            using var request = CreateRequest(options, new HttpMethod("MKCOL"), BuildUri(scoped, "")); using var response = await client.SendAsync(request, token);
            if (response.StatusCode is not (HttpStatusCode.Created or HttpStatusCode.MethodNotAllowed) && !response.IsSuccessStatusCode) EnsureSuccess(response, "创建远程目录");
        }
    }
    private static void EnsureSuccess(HttpResponseMessage response, string action)
    {
        if (!response.IsSuccessStatusCode && (int)response.StatusCode != 207) throw new HttpRequestException($"{action}失败：{(int)response.StatusCode} {response.ReasonPhrase}");
    }
    private static void CopyTree(string source, string target)
    {
        var enumeration = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*", enumeration))
        {
            var relative = Path.GetRelativePath(source, file);
            var destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, true);
        }
    }
}
