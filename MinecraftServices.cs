using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace McProfileStudio;

public static class SettingsStore
{
    public static readonly string Root = ResolveRoot();
    private static readonly string FilePath = Path.Combine(Root, "settings.json");

    private static string ResolveRoot()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var previewRoot = Path.Combine(appData, "McProfileStudio.UiPreview");
        return PreviewTheme.Enabled && File.Exists(Path.Combine(previewRoot, "settings.json"))
            ? previewRoot : Path.Combine(appData, "McProfileStudio");
    }
    public static AppSettings Load()
    {
        AppSettings settings;
        try { settings = Read(FilePath); }
        catch (FileNotFoundException) { return LoadBackup(); }
        catch (DirectoryNotFoundException) { return new(); }
        catch (JsonException ex)
        {
            AppLog.Error("本机设置损坏，尝试读取上一次保存", ex);
            try { File.Copy(FilePath, FilePath + $".corrupt-{Guid.NewGuid():N}", false); }
            catch (IOException backupError) { AppLog.Error("保留损坏设置失败", backupError); }
            catch (UnauthorizedAccessException backupError) { AppLog.Error("保留损坏设置失败", backupError); }
            return LoadBackup();
        }
        if (MinecraftKeyCodes.MigrateSettings(settings))
        {
            // Keep loaded settings even if migration cannot be persisted (e.g. a read-only profile).
            try { File.Copy(FilePath, FilePath + ".keymap-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak", false); Save(settings); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return settings;
    }
    internal static AppSettings Read(string path)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? throw new JsonException("设置为空。");
        if (settings.KeyProfiles == null || settings.ModKeyProfiles == null || settings.PackProfiles == null ||
            settings.FavoriteModProfiles == null || settings.ModConfigScopes == null ||
            settings.ActiveModConfigScopeIds == null || settings.ShaderPreviews == null ||
            settings.PackOrder == null || settings.EnabledPacks == null || settings.FavoriteMods == null)
            throw new JsonException("设置缺少必要的数据结构。");
        return settings;
    }
    private static AppSettings LoadBackup()
    {
        try { return Read(FilePath + ".previous"); }
        catch (FileNotFoundException) { return new(); }
        catch (JsonException ex) { AppLog.Error("上一次保存也无法读取", ex); return new(); }
    }
    public static void Save(AppSettings value)
    {
        MinecraftKeyCodes.MigrateSettings(value);
        var bindings = value.ModKeyProfiles.Values.SelectMany(group => group.Values)
            .Concat(value.KeyProfiles.Values.SelectMany(profile => profile.ModBindings.Values.SelectMany(group => group.Values)))
            .Concat(value.KeyProfiles.Values.SelectMany(profile => (profile.SemanticBindings ?? []).Select(item => item.Value)));
        foreach (var binding in bindings)
            if (!int.TryParse(binding, out _) && !MinecraftKeyCodes.IsValid(binding)) throw new InvalidOperationException($"键位名称不受 Minecraft 支持：{binding}");
        Directory.CreateDirectory(Root);
        var temp = FilePath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
            if (File.Exists(FilePath))
            {
                string? previous = FilePath + ".previous";
                try { Read(FilePath); }
                catch (JsonException) { previous = null; }
                File.Replace(temp, FilePath, previous);
            }
            else File.Move(temp, FilePath);
        }
        finally { DeleteTemporaryFile(temp); }
    }

    internal static void DeleteTemporaryFile(string path)
    {
        try { File.Delete(path); }
        catch (IOException ex) { AppLog.Error("清理临时文件失败", ex); }
        catch (UnauthorizedAccessException ex) { AppLog.Error("清理临时文件失败", ex); }
    }
}

public static class MinecraftConfig
{
    public readonly record struct LibraryMirrorProgress(long EntriesVisited, long FilesCopied);

    public static Dictionary<string, ModInfo> ScanMods(string instance)
    {
        var result = new Dictionary<string, ModInfo>(StringComparer.OrdinalIgnoreCase) { ["minecraft"] = new() { Id = "minecraft", EnglishName = "Minecraft", ChineseName = "我的世界" } };
        var dependencyIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(instance, "mods"); if (!Directory.Exists(dir)) return result;
        foreach (var jar in Directory.EnumerateFiles(dir, "*.jar"))
        {
            try
            {
                using var zip = ZipFile.OpenRead(jar); string id = "", name = "", version = "", loader = ""; var dependencies = new List<string>(); var declaredMods = new List<(string Id, string Name, string Version)>();
                var fabric = zip.GetEntry("fabric.mod.json");
                if (fabric != null) { loader = "Fabric"; using var doc = JsonDocument.Parse(fabric.Open()); id = Text(doc.RootElement, "id"); name = Text(doc.RootElement, "name"); version = Text(doc.RootElement, "version"); if (doc.RootElement.TryGetProperty("depends", out var deps) && deps.ValueKind == JsonValueKind.Object) dependencies.AddRange(deps.EnumerateObject().Select(x => x.Name)); }
                var quilt = zip.GetEntry("quilt.mod.json");
                if (quilt != null) { loader = "Quilt"; using var doc = JsonDocument.Parse(quilt.Open()); if (doc.RootElement.TryGetProperty("quilt_loader", out var q)) { id = Text(q, "id"); version = Text(q, "version"); if (q.TryGetProperty("metadata", out var md)) name = Text(md, "name"); if (q.TryGetProperty("depends", out var deps) && deps.ValueKind == JsonValueKind.Array) foreach (var d in deps.EnumerateArray()) if (d.TryGetProperty("id", out var di)) dependencies.Add(di.GetString() ?? ""); } }
                var neoToml = zip.GetEntry("META-INF/neoforge.mods.toml");
                var forgeToml = zip.GetEntry("META-INF/mods.toml");
                var toml = neoToml ?? forgeToml;
                if (toml != null)
                {
                    loader = neoToml != null ? "NeoForge" : "Forge"; using var sr = new StreamReader(toml.Open()); var raw = sr.ReadToEnd();
                    declaredMods.AddRange(ParseForgeModBlocks(raw));
                    if (declaredMods.Count > 0) (id, name, version) = declaredMods[0];
                    dependencies.AddRange(ParseForgeDependencies(raw));
                }
                if (string.IsNullOrWhiteSpace(id)) id = Regex.Replace(Path.GetFileNameWithoutExtension(jar), @"[-_]?\d.*$", "").ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(name)) name = id.Replace('_', ' ');
                var descriptors = declaredMods.Count > 0 ? declaredMods : [(id, name, version)];
                foreach (var descriptor in descriptors.Where(item => !string.IsNullOrWhiteSpace(item.Id)))
                {
                    var resolvedName = string.IsNullOrWhiteSpace(descriptor.Name) ? descriptor.Id.Replace('_', ' ') : descriptor.Name;
                    var info = new ModInfo { Id = descriptor.Id, Version = NormalizeDescriptorVersion(descriptor.Version, jar, ReadManifestVersion(zip)), Loader = loader, EnglishName = resolvedName, JarPath = jar };
                    LoadLang(zip, info, "en_us", info.EnglishTranslations); LoadLang(zip, info, "zh_cn", info.ChineseTranslations);
                    info.ChineseName = ResolveChineseModName(info); result[info.Id] = info;
                }
                foreach (var dep in dependencies) if (!IsLoader(dep)) dependencyIds.Add(dep);
            }
            catch { }
        }
        foreach (var id in dependencyIds) if (result.TryGetValue(id, out var info)) info.IsLibrary = true;
        return result;
    }

    private static IEnumerable<(string Id, string Name, string Version)> ParseForgeModBlocks(string raw)
    {
        foreach (Match block in Regex.Matches(raw, @"(?ms)^\s*\[\[mods\]\]\s*(.*?)(?=^\s*\[\[|\z)"))
        {
            var body = block.Groups[1].Value;
            var id = Regex.Match(body, "(?m)^\\s*modId\\s*=\\s*\"([^\"]+)\"").Groups[1].Value;
            if (string.IsNullOrWhiteSpace(id)) continue;
            var name = Regex.Match(body, "(?m)^\\s*displayName\\s*=\\s*\"([^\"]+)\"").Groups[1].Value;
            var version = Regex.Match(body, "(?m)^\\s*version\\s*=\\s*\"([^\"]+)\"").Groups[1].Value;
            yield return (id, name, version);
        }
    }

    private static IEnumerable<string> ParseForgeDependencies(string raw)
    {
        foreach (Match block in Regex.Matches(raw, @"(?ms)^\s*\[\[dependencies\.[^\]]+\]\]\s*(.*?)(?=^\s*\[\[|\z)"))
        {
            var id = Regex.Match(block.Groups[1].Value, "(?m)^\\s*modId\\s*=\\s*\"([^\"]+)\"").Groups[1].Value;
            if (!string.IsNullOrWhiteSpace(id)) yield return id;
        }
    }

    private static string Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    private static string ReadManifestVersion(ZipArchive zip)
    {
        try
        {
            var entry = zip.GetEntry("META-INF/MANIFEST.MF"); if (entry == null) return "";
            using var reader = new StreamReader(entry.Open());
            foreach (var raw in reader.ReadToEnd().Replace("\r\n ", "").Split('\n'))
            {
                var line = raw.Trim();
                foreach (var key in new[] { "Implementation-Version:", "Specification-Version:" })
                    if (line.StartsWith(key, StringComparison.OrdinalIgnoreCase)) return line[key.Length..].Trim();
            }
        }
        catch { }
        return "";
    }

    private static string NormalizeDescriptorVersion(string version, string jar, string manifestVersion)
    {
        if (!string.IsNullOrWhiteSpace(version) && !version.Contains("${", StringComparison.Ordinal)) return version.Trim();
        if (!string.IsNullOrWhiteSpace(manifestVersion) && !manifestVersion.Contains("${", StringComparison.Ordinal)) return manifestVersion.Trim();
        var matches = Regex.Matches(Path.GetFileNameWithoutExtension(jar), @"(?<!\d)(\d+\.\d+(?:\.\d+)*(?:[-+][0-9A-Za-z.-]+)?)(?!\d)");
        return matches.Count > 0 ? matches[^1].Groups[1].Value : "";
    }
    private static bool IsLoader(string id) => new[] { "minecraft", "java", "fabricloader", "fabric-api", "forge", "neoforge", "quilt_loader" }.Contains(id, StringComparer.OrdinalIgnoreCase);
    private static void LoadLang(ZipArchive zip, ModInfo info, string locale, Dictionary<string, string> target)
    {
        var options = new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
        foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith($"/lang/{locale}.json", StringComparison.OrdinalIgnoreCase))) try { using var doc = JsonDocument.Parse(entry.Open(), options); foreach (var p in doc.RootElement.EnumerateObject()) if (p.Value.ValueKind == JsonValueKind.String) target[p.Name] = p.Value.GetString() ?? ""; } catch { }
    }
    private static string FindModName(Dictionary<string, string> lang, string id)
    {
        foreach (var key in new[] { $"modmenu.nameTranslation.{id}", $"mod.{id}.name", $"{id}.name" }) if (lang.TryGetValue(key, out var value)) return value;
        return "";
    }

    private static string ResolveChineseModName(ModInfo info)
    {
        var bundled = FindModName(info.ChineseTranslations, info.Id);
        if (!string.IsNullOrWhiteSpace(bundled)) return bundled;
        if (ModNameLocalization.ContainsChinese(info.EnglishName)) return info.EnglishName;
        return ModNameLocalization.Find(info.Id, info.EnglishName, info.JarPath);
    }

    public static ModInfo MatchKeyToMod(string optionKey, Dictionary<string, ModInfo> mods)
    {
        var translationKey = optionKey.StartsWith("key_") ? optionKey[4..] : optionKey;
        var exact = mods.Values.FirstOrDefault(m => m.EnglishTranslations.ContainsKey(translationKey) || m.ChineseTranslations.ContainsKey(translationKey));
        if (exact != null) return exact;
        var id = GuessMod(optionKey, mods.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase));
        return mods.TryGetValue(id, out var found) ? found : new ModInfo { Id = "未识别", EnglishName = "Unknown mod", ChineseName = "未识别模组" };
    }

    public static string ExtractPackPreview(string packPath)
    {
        var cache = Path.Combine(SettingsStore.Root, "previews"); Directory.CreateDirectory(cache); var target = Path.Combine(cache, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(packPath)))[..20] + ".png");
        try { if (Directory.Exists(packPath)) { var image = Path.Combine(packPath, "pack.png"); if (File.Exists(image)) { File.Copy(image, target, true); return target; } }
            else { using var zip = ZipFile.OpenRead(packPath); var entry = zip.GetEntry("pack.png") ?? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("/pack.png", StringComparison.OrdinalIgnoreCase)); if (entry != null) { entry.ExtractToFile(target, true); return target; } } }
        catch { }
        return "";
    }

    public static string ReadPackDescription(string packPath)
    {
        try
        {
            Stream? stream = null;
            if (Directory.Exists(packPath)) { var file = Path.Combine(packPath, "pack.mcmeta"); if (File.Exists(file)) stream = File.OpenRead(file); }
            else { var zip = ZipFile.OpenRead(packPath); var entry = zip.GetEntry("pack.mcmeta") ?? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("/pack.mcmeta", StringComparison.OrdinalIgnoreCase)); if (entry != null) stream = new OwnedZipStream(entry.Open(), zip); else zip.Dispose(); }
            if (stream == null) return "暂无资源包说明"; using (stream) using (var doc = JsonDocument.Parse(stream)) { if (doc.RootElement.TryGetProperty("pack", out var pack) && pack.TryGetProperty("description", out var description)) return FlattenText(description); }
        }
        catch { }
        return "暂无资源包说明";
    }

    public static string GetResourcePackCompatibility(string instance, string packPath) =>
        GetResourcePackCompatibility(ReadPackFormatFromInstance(instance), packPath);

    internal static string GetResourcePackCompatibility(int? target, string packPath)
    {
        if (target == null || ReadPackFormats(packPath) is not { } supported) return "";
        if (target >= supported.Min && target <= supported.Max) return "";
        return target < supported.Min
            ? $"⚠ 该资源包面向更高版本（支持格式 {FormatRange(supported)}，当前游戏格式 {target}）"
            : $"⚠ 该资源包面向较旧版本（支持格式 {FormatRange(supported)}，当前游戏格式 {target}）";
    }

    private static string FormatRange((int Min, int Max) value) => value.Min == value.Max ? value.Min.ToString() : $"{value.Min}-{value.Max}";

    internal static int? ReadPackFormatFromInstance(string instance)
    {
        if (!Directory.Exists(instance)) return null;
        foreach (var jar in Directory.EnumerateFiles(instance, "*.jar", SearchOption.TopDirectoryOnly))
        {
            try { using var zip = ZipFile.OpenRead(jar); var entry = zip.GetEntry("pack.mcmeta"); if (entry == null) continue; using var doc = JsonDocument.Parse(entry.Open()); if (doc.RootElement.GetProperty("pack").TryGetProperty("pack_format", out var format) && format.TryGetInt32(out var value)) return value; }
            catch { }
        }
        return null;
    }

    private static (int Min, int Max)? ReadPackFormats(string packPath)
    {
        try
        {
            Stream? stream = null;
            if (Directory.Exists(packPath)) { var file = Path.Combine(packPath, "pack.mcmeta"); if (File.Exists(file)) stream = File.OpenRead(file); }
            else { var zip = ZipFile.OpenRead(packPath); var entry = zip.GetEntry("pack.mcmeta"); if (entry != null) stream = new OwnedZipStream(entry.Open(), zip); else zip.Dispose(); }
            if (stream == null) return null;
            using (stream) using (var doc = JsonDocument.Parse(stream))
            {
                var pack = doc.RootElement.GetProperty("pack"); var format = pack.GetProperty("pack_format").GetInt32();
                if (!pack.TryGetProperty("supported_formats", out var supported)) return (format, format);
                if (supported.ValueKind == JsonValueKind.Array && supported.GetArrayLength() >= 2) return (supported[0].GetInt32(), supported[1].GetInt32());
                if (supported.ValueKind == JsonValueKind.Object)
                {
                    var min = supported.TryGetProperty("min_inclusive", out var minValue) ? minValue.GetInt32() : format;
                    var max = supported.TryGetProperty("max_inclusive", out var maxValue) ? maxValue.GetInt32() : format; return (min, max);
                }
                if (supported.TryGetInt32(out var single)) return (single, single);
                return (format, format);
            }
        }
        catch { return null; }
    }
    private static string FlattenText(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? "";
        if (value.ValueKind == JsonValueKind.Array) return string.Concat(value.EnumerateArray().Select(FlattenText));
        if (value.ValueKind == JsonValueKind.Object) { var prefix = ""; if (value.TryGetProperty("color", out var c) && c.ValueKind == JsonValueKind.String) prefix += ColorCode(c.GetString() ?? ""); if (value.TryGetProperty("bold", out var b) && b.ValueKind == JsonValueKind.True) prefix += "§l"; if (value.TryGetProperty("italic", out var i) && i.ValueKind == JsonValueKind.True) prefix += "§o"; if (value.TryGetProperty("underlined", out var u) && u.ValueKind == JsonValueKind.True) prefix += "§n"; if (value.TryGetProperty("strikethrough", out var s) && s.ValueKind == JsonValueKind.True) prefix += "§m"; var text = value.TryGetProperty("text", out var t) ? FlattenText(t) : ""; if (value.TryGetProperty("extra", out var e)) text += FlattenText(e); return prefix + text + "§r"; }
        return "";
    }
    private static string ColorCode(string color) => color.ToLowerInvariant() switch { "black"=>"§0","dark_blue"=>"§1","dark_green"=>"§2","dark_aqua"=>"§3","dark_red"=>"§4","dark_purple"=>"§5","gold"=>"§6","gray"=>"§7","dark_gray"=>"§8","blue"=>"§9","green"=>"§a","aqua"=>"§b","red"=>"§c","light_purple"=>"§d","yellow"=>"§e","white"=>"§f",_=>"" };
    private sealed class OwnedZipStream(Stream inner, ZipArchive owner) : Stream
    {
        public override bool CanRead => inner.CanRead; public override bool CanSeek => inner.CanSeek; public override bool CanWrite => false; public override long Length => inner.Length; public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush(); public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count); public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin); public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException(); protected override void Dispose(bool disposing) { if (disposing) { inner.Dispose(); owner.Dispose(); } base.Dispose(disposing); }
    }
    public static Dictionary<string, string> ReadOptions(string instance)
    {
        var file = Path.Combine(instance, "options.txt");
        return ReadOptionsFile(file);
    }
    public static Dictionary<string, string> ReadOptionsFile(string file)
    {
        if (!File.Exists(file)) return [];
        return File.ReadLines(file).Select(ParseLine).Where(x => x.HasValue).Select(x => x.GetValueOrDefault()).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
    }
    public static List<string> ParseResourcePacks(string value)
    {
        try { return (JsonSerializer.Deserialize<List<string>>(value) ?? []).Where(x => x.StartsWith("file/", StringComparison.OrdinalIgnoreCase)).Select(x => x[5..]).ToList(); }
        catch { return Regex.Matches(value, "\\\"file/((?:\\\\.|[^\\\"])*)\\\"").Select(m => Regex.Unescape(m.Groups[1].Value)).ToList(); }
    }
    public static string ReadShaderSelection(string directory)
    {
        var modIds = DetectModIds(directory);
        var hasIris = modIds.Contains("iris");
        var hasOculus = modIds.Contains("oculus");
        var candidates = hasIris && !hasOculus
            ? new[] { (Path.Combine(directory, "config", "iris.properties"), "shaderPack") }
            : hasOculus && !hasIris
                ? new[] { (Path.Combine(directory, "config", "oculus.properties"), "shaderPack") }
                : !hasIris && !hasOculus
                    ? new[]
                    {
                        (Path.Combine(directory, "config", "iris.properties"), "shaderPack"),
                        (Path.Combine(directory, "config", "oculus.properties"), "shaderPack"),
                        (Path.Combine(directory, "optionsof.txt"), "ofShaderPack")
                    }
                    : [];
        foreach (var pair in candidates)
        {
            var value = ReadJavaProperty(pair.Item1, pair.Item2);
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return "";
    }
    internal static PackItem? FindShaderPack(IEnumerable<PackItem> library, string name)
    {
        var match = library.FirstOrDefault(pack => pack.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (match != null || !name.Contains(@"\u", StringComparison.Ordinal)) return match;
        // Some saved drafts contain a Java property escape sequence instead of the decoded filename.
        var decoded = DecodeJavaPropertyValue(name);
        return library.FirstOrDefault(pack => pack.Name.Equals(decoded, StringComparison.OrdinalIgnoreCase));
    }
    public static string ReadJavaProperty(string file, string key)
    {
        if (!File.Exists(file)) return "";
        return ReadPropertyLines(File.ReadAllLines(file))
            .Where(line => line.Key == key).Select(line => DecodeJavaPropertyValue(line.Value)).LastOrDefault() ?? "";
    }
    public static string EncodeJavaPropertyValue(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (character is '\\' or '=' or ':' or '#' or '!' or ' ') builder.Append('\\').Append(character);
            else if (character < 0x20 || character > 0x7E) builder.Append("\\u").Append(((int)character).ToString("X4"));
            else builder.Append(character);
        }
        return builder.ToString();
    }
    public static string DecodeJavaPropertyValue(string value)
    {
        return Regex.Replace(value, @"\\(?:u([0-9a-fA-F]{4})|(.))", match =>
            match.Groups[1].Success ? ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString()
            : match.Groups[2].Value switch { "t" => "\t", "r" => "\r", "n" => "\n", "f" => "\f", var escaped => escaped });
    }
    public static void PatchJavaProperty(string file, string key, string value, bool createIfMissing = false)
        => PatchJavaProperties(file, new Dictionary<string, string> { [key] = value }, createIfMissing);

    public static void PatchJavaProperties(string file, IReadOnlyDictionary<string, string> changes, bool createIfMissing = false)
    {
        var existed = File.Exists(file);
        if (!existed && !createIfMissing) return;
        var parent = Path.GetDirectoryName(file); if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
        var original = existed ? File.ReadAllLines(file) : ["# Managed by MC Profile Studio"];
        var lines = ReadPropertyLines(original).Where(line => !changes.ContainsKey(line.Key))
            .SelectMany(line => original[line.Start..line.End]).ToList();
        lines.InsertRange(0, changes.Select(pair => $"{EncodeJavaPropertyValue(pair.Key)}={EncodeJavaPropertyValue(pair.Value)}"));
        var temporary = file + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllLines(temporary, lines, new UTF8Encoding(false));
            foreach (var (key, value) in changes)
                if (ReadJavaProperty(temporary, key) != value) throw new IOException($"光影配置回读校验失败：{key}");
            CommitConfigFile(temporary, file, existed);
        }
        finally { SettingsStore.DeleteTemporaryFile(temporary); }
    }
    private static IEnumerable<(string Key, string Value, int Start, int End)> ReadPropertyLines(string[] lines)
    {
        for (var index = 0; index < lines.Length;)
        {
            var start = index;
            var line = lines[index++].TrimStart(' ', '\t', '\f');
            if (line.Length == 0 || line[0] is '#' or '!')
            {
                yield return ("", "", start, index);
                continue;
            }
            while ((line.Length - line.TrimEnd('\\').Length) % 2 != 0)
            {
                line = line[..^1];
                if (index == lines.Length) break;
                line += lines[index++].TrimStart(' ', '\t', '\f');
            }
            var split = 0;
            for (; split < line.Length; split++)
            {
                if (line[split] is '=' or ':' or ' ' or '\t' or '\f') break;
                if (line[split] == '\\' && split + 1 < line.Length) split++;
            }
            var value = line[split..].TrimStart(' ', '\t', '\f');
            if (value.Length > 0 && value[0] is '=' or ':') value = value[1..].TrimStart(' ', '\t', '\f');
            yield return (DecodeJavaPropertyValue(line[..split]), value, start, index);
        }
    }

    private static void CommitConfigFile(string temporary, string file, bool existed)
    {
        if (existed) File.Replace(temporary, file, file + ".mcprofilestudio.bak");
        else File.Move(temporary, file);
    }
    private static KeyValuePair<string, string>? ParseLine(string line) { var i = line.IndexOf(':'); return i <= 0 ? null : new(line[..i], line[(i + 1)..]); }

    internal static bool HasInitializedClientOptions(IReadOnlyDictionary<string, string> options) =>
        options.Keys.Any(key => key.StartsWith("key_", StringComparison.Ordinal)) &&
        (options.ContainsKey("lang") || options.ContainsKey("fov") || options.ContainsKey("soundCategory_master"));

    internal static void PatchInitializedKeyBindings(string instance, IReadOnlyDictionary<string, string> changes)
    {
        var options = ReadOptions(instance);
        if (!HasInitializedClientOptions(options))
            throw new InvalidOperationException("请先启动该实例，进入主菜单后正常退出，让 Minecraft 和 Mod 生成默认键位。");
        var registered = changes.Where(change => change.Key.StartsWith("key_", StringComparison.Ordinal) && options.ContainsKey(change.Key))
            .ToDictionary(change => change.Key, change => change.Value, StringComparer.Ordinal);
        if (registered.Count == 0) throw new InvalidOperationException("当前方案没有匹配到已注册的键位。");
        PatchOptions(instance, registered);
    }

    public static void PatchOptions(string instance, IReadOnlyDictionary<string, string> changes) =>
        PatchOptions(instance, changes, null);

    internal static void PatchOptions(string instance, IReadOnlyDictionary<string, string> changes, int? launchDataVersion)
    {
        var file = Path.Combine(instance, "options.txt");
        Directory.CreateDirectory(instance);
        var existed = File.Exists(file);
        var originalLines = (existed ? File.ReadAllLines(file) : []).ToList();
        var detectedDataVersion = ReadMinecraftDataVersion(instance) ?? launchDataVersion;
        if (launchDataVersion.HasValue && detectedDataVersion != launchDataVersion)
            throw new InvalidOperationException("初始化期间客户端版本发生了变化，键位仍未写入。");
        var existingDataVersion = originalLines.Select(ParseLine).Where(item => item?.Key == "version").Select(item => int.TryParse(item?.Value, out var value) ? value : (int?)null).FirstOrDefault(value => value.HasValue);
        var targetDataVersion = detectedDataVersion ?? existingDataVersion;
        if (targetDataVersion == null) throw new InvalidOperationException("无法从目标客户端 JAR 或 options.txt 识别 Minecraft DataVersion。为避免跨版本写入导致整份设置被重置，本次未覆盖。");
        if (existingDataVersion is int existing && detectedDataVersion is int detected && existing != detected)
            throw new InvalidOperationException("options.txt 仍属于另一个 Minecraft 版本。请先启动目标实例一次并正常退出，让 Minecraft 迁移原配置后再应用。");
        var normalizedChanges = NormalizeKeyOptionValues(changes, targetDataVersion.Value);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lines = originalLines.Select(line =>
        {
            var parsed = ParseLine(line);
            if (parsed is { Key: "version" }) return $"version:{targetDataVersion.Value}";
            if (parsed is { } p && normalizedChanges.TryGetValue(p.Key, out var value)) { seen.Add(p.Key); return $"{p.Key}:{value}"; }
            return line;
        }).ToList();
        foreach (var pair in normalizedChanges.Where(p => !seen.Contains(p.Key))) lines.Add($"{pair.Key}:{pair.Value}");
        if (!lines.Any(line => line.StartsWith("version:", StringComparison.Ordinal)))
            lines.Insert(0, $"version:{targetDataVersion.Value}");

        var temporary = file + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllLines(temporary, lines, new UTF8Encoding(false));
            var written = ReadOptionsFile(temporary);
            if (!written.TryGetValue("version", out var versionText) || versionText != targetDataVersion.Value.ToString()) throw new IOException("options.txt DataVersion 回读校验失败。");
            foreach (var pair in normalizedChanges)
                if (!written.TryGetValue(pair.Key, out var value) || !value.Equals(pair.Value, StringComparison.Ordinal)) throw new IOException($"options.txt 回读校验失败：{pair.Key}");
            CommitConfigFile(temporary, file, existed);
        }
        finally
        {
            SettingsStore.DeleteTemporaryFile(temporary);
        }
    }

    private static Dictionary<string, string> NormalizeKeyOptionValues(IReadOnlyDictionary<string, string> changes, int dataVersion)
    {
        var result = new Dictionary<string, string>(changes, StringComparer.Ordinal);
        var keyValues = changes.Where(pair => pair.Key.StartsWith("key_", StringComparison.Ordinal)).ToList();
        if (keyValues.Count == 0) return result;
        if (dataVersion < 1519)
        {
            foreach (var pair in keyValues)
            {
                if (int.TryParse(pair.Value, out _)) continue;
                if (!TryModernToLegacyKey(pair.Value, out var legacy)) throw new InvalidOperationException($"键位 {pair.Key} 无法转换为 1.13 之前的数字键码：{pair.Value}");
                result[pair.Key] = legacy.ToString();
            }
            return result;
        }
        foreach (var pair in keyValues)
        {
            var normalized = MinecraftKeyCodes.Normalize(pair.Value);
            if (MinecraftKeyCodes.IsValid(normalized)) { result[pair.Key] = normalized; continue; }
            if (int.TryParse(pair.Value, out var legacy) && TryLegacyToModernKey(legacy, out var modern)) { result[pair.Key] = modern; continue; }
            throw new InvalidOperationException($"键位 {pair.Key} 的值无法转换为当前 Minecraft 格式：{pair.Value}");
        }
        return result;
    }

    private static readonly Dictionary<string, int> ModernToLegacyKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["key.keyboard.unknown"] = 0, ["key.keyboard.escape"] = 1, ["key.keyboard.1"] = 2, ["key.keyboard.2"] = 3, ["key.keyboard.3"] = 4, ["key.keyboard.4"] = 5, ["key.keyboard.5"] = 6, ["key.keyboard.6"] = 7, ["key.keyboard.7"] = 8, ["key.keyboard.8"] = 9, ["key.keyboard.9"] = 10, ["key.keyboard.0"] = 11,
        ["key.keyboard.minus"] = 12, ["key.keyboard.equal"] = 13, ["key.keyboard.backspace"] = 14, ["key.keyboard.tab"] = 15, ["key.keyboard.q"] = 16, ["key.keyboard.w"] = 17, ["key.keyboard.e"] = 18, ["key.keyboard.r"] = 19, ["key.keyboard.t"] = 20, ["key.keyboard.y"] = 21, ["key.keyboard.u"] = 22, ["key.keyboard.i"] = 23, ["key.keyboard.o"] = 24, ["key.keyboard.p"] = 25,
        ["key.keyboard.left.bracket"] = 26, ["key.keyboard.right.bracket"] = 27, ["key.keyboard.enter"] = 28, ["key.keyboard.left.control"] = 29, ["key.keyboard.a"] = 30, ["key.keyboard.s"] = 31, ["key.keyboard.d"] = 32, ["key.keyboard.f"] = 33, ["key.keyboard.g"] = 34, ["key.keyboard.h"] = 35, ["key.keyboard.j"] = 36, ["key.keyboard.k"] = 37, ["key.keyboard.l"] = 38, ["key.keyboard.semicolon"] = 39, ["key.keyboard.apostrophe"] = 40, ["key.keyboard.grave.accent"] = 41,
        ["key.keyboard.left.shift"] = 42, ["key.keyboard.backslash"] = 43, ["key.keyboard.z"] = 44, ["key.keyboard.x"] = 45, ["key.keyboard.c"] = 46, ["key.keyboard.v"] = 47, ["key.keyboard.b"] = 48, ["key.keyboard.n"] = 49, ["key.keyboard.m"] = 50, ["key.keyboard.comma"] = 51, ["key.keyboard.period"] = 52, ["key.keyboard.slash"] = 53, ["key.keyboard.right.shift"] = 54, ["key.keyboard.left.alt"] = 56, ["key.keyboard.space"] = 57,
        ["key.keyboard.f1"] = 59, ["key.keyboard.f2"] = 60, ["key.keyboard.f3"] = 61, ["key.keyboard.f4"] = 62, ["key.keyboard.f5"] = 63, ["key.keyboard.f6"] = 64, ["key.keyboard.f7"] = 65, ["key.keyboard.f8"] = 66, ["key.keyboard.f9"] = 67, ["key.keyboard.f10"] = 68, ["key.keyboard.f11"] = 87, ["key.keyboard.f12"] = 88,
        ["key.keyboard.home"] = 199, ["key.keyboard.up"] = 200, ["key.keyboard.page.up"] = 201, ["key.keyboard.left"] = 203, ["key.keyboard.right"] = 205, ["key.keyboard.end"] = 207, ["key.keyboard.down"] = 208, ["key.keyboard.page.down"] = 209, ["key.keyboard.insert"] = 210, ["key.keyboard.delete"] = 211,
        ["key.keyboard.caps.lock"] = 58, ["key.keyboard.num.lock"] = 69, ["key.keyboard.scroll.lock"] = 70,
        ["key.keyboard.keypad.7"] = 71, ["key.keyboard.keypad.8"] = 72, ["key.keyboard.keypad.9"] = 73, ["key.keyboard.keypad.subtract"] = 74,
        ["key.keyboard.keypad.4"] = 75, ["key.keyboard.keypad.5"] = 76, ["key.keyboard.keypad.6"] = 77, ["key.keyboard.keypad.add"] = 78,
        ["key.keyboard.keypad.1"] = 79, ["key.keyboard.keypad.2"] = 80, ["key.keyboard.keypad.3"] = 81, ["key.keyboard.keypad.0"] = 82, ["key.keyboard.keypad.decimal"] = 83,
        ["key.keyboard.keypad.multiply"] = 55, ["key.keyboard.keypad.divide"] = 181, ["key.keyboard.keypad.enter"] = 156, ["key.keyboard.keypad.equal"] = 141,
        ["key.keyboard.right.control"] = 157, ["key.keyboard.right.alt"] = 184, ["key.keyboard.print.screen"] = 183, ["key.keyboard.pause"] = 197,
        ["key.keyboard.left.win"] = 219, ["key.keyboard.right.win"] = 220, ["key.keyboard.menu"] = 221,
        ["key.mouse.left"] = -100, ["key.mouse.right"] = -99, ["key.mouse.middle"] = -98, ["key.mouse.4"] = -97, ["key.mouse.5"] = -96
    };
    private static bool TryModernToLegacyKey(string value, out int key)
    {
        key = 0; if (value.Contains(':')) return false; return ModernToLegacyKeys.TryGetValue(MinecraftKeyCodes.Normalize(value), out key);
    }
    internal static bool TryLegacyToModernKey(int value, out string key)
    {
        key = ModernToLegacyKeys.FirstOrDefault(item => item.Value == value).Key ?? ""; return key.Length > 0;
    }

    public static int? ReadMinecraftDataVersion(string instance)
    {
        if (!Directory.Exists(instance)) return null;
        var instanceName = Path.GetFileName(Path.TrimEndingDirectorySeparator(instance));
        var candidates = new HashSet<int>();
        foreach (var jar in Directory.EnumerateFiles(instance, "*.jar", SearchOption.TopDirectoryOnly))
        {
            try
            {
                using var zip = ZipFile.OpenRead(jar);
                var entry = zip.GetEntry("version.json");
                if (entry == null) continue;
                using var stream = entry.Open();
                using var document = JsonDocument.Parse(stream);
                if (!document.RootElement.TryGetProperty("world_version", out var value) || !value.TryGetInt32(out var version)) continue;
                if (Path.GetFileNameWithoutExtension(jar).Equals(instanceName, StringComparison.OrdinalIgnoreCase)) return version;
                candidates.Add(version);
            }
            catch { }
        }
        return candidates.Count == 1 ? candidates.Single() : null;
    }

    public static HashSet<string> DetectModIds(string instance)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "minecraft" };
        var dir = Path.Combine(instance, "mods"); if (!Directory.Exists(dir)) return result;
        foreach (var jar in Directory.EnumerateFiles(dir, "*.jar"))
        {
            try
            {
                using var zip = ZipFile.OpenRead(jar);
                var hasDescriptor = false;
                foreach (var name in new[] { "fabric.mod.json", "quilt.mod.json" })
                {
                    var entry = zip.GetEntry(name);
                    if (entry == null) continue;
                    hasDescriptor = true;
                    using var stream = entry.Open();
                    using var doc = JsonDocument.Parse(stream);
                    result.Add(Text(doc.RootElement, "id"));
                    if (doc.RootElement.TryGetProperty("quilt_loader", out var q)) result.Add(Text(q, "id"));
                }
                var toml = zip.GetEntry("META-INF/neoforge.mods.toml") ?? zip.GetEntry("META-INF/mods.toml");
                if (toml != null)
                {
                    hasDescriptor = true;
                    using var reader = new StreamReader(toml.Open());
                    foreach (var descriptor in ParseForgeModBlocks(reader.ReadToEnd())) result.Add(descriptor.Id);
                }
                if (!hasDescriptor)
                    result.Add(Regex.Replace(Path.GetFileNameWithoutExtension(jar), @"[-_]?\d.*$", "").ToLowerInvariant());
            }
            catch { }
        }
        result.Remove(""); return result;
    }

    public static string GuessMod(string optionKey, HashSet<string> mods)
    {
        var lower = optionKey.ToLowerInvariant();
        var vanilla = new[] { "attack", "use", "forward", "left", "back", "right", "jump", "sneak", "sprint", "drop", "inventory", "chat", "playerlist", "pickitem", "command", "socialinteractions", "screenshot", "toggleperspective", "fullscreen", "spectatoroutlines", "swapoffhand", "savehotbaractivator", "loadhotbaractivator", "advancements", "hotbar" };
        if (lower.StartsWith("key_key.") && vanilla.Any(v => lower.Contains("key." + v))) return "minecraft";
        return mods.Where(m => m != "minecraft" && m.Length > 2).OrderByDescending(m => m.Length).FirstOrDefault(m => lower.Contains(m.Replace("-", "")) || lower.Contains(m)) ?? "未识别";
    }

    public static void MirrorLibrary(string source, string destination)
    {
        MirrorLibrary(source, destination, null);
    }

    public static void MirrorLibrary(string source, string destination, IProgress<LibraryMirrorProgress>? progress)
    {
        if (!Directory.Exists(source)) return;
        MirrorLibraryEntries(source, destination, Directory.EnumerateFileSystemEntries(source).Select(path => Path.GetFileName(path)), progress);
    }

    public static void MirrorLibraryEntries(string source, string destination, IEnumerable<string> names, IProgress<LibraryMirrorProgress>? progress)
    {
        if (!Directory.Exists(source)) return;
        var sourceReal = ResolveDirectory(source); var destinationReal = ResolveDirectory(destination);
        if (sourceReal.Equals(destinationReal, StringComparison.OrdinalIgnoreCase)) return;
        Directory.CreateDirectory(destination);
        var tracker = new LibraryMirrorTracker(progress);
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(name) || !Path.GetFileName(name).Equals(name, StringComparison.Ordinal)) continue;
            var path = Path.Combine(source, name);
            var target = Path.Combine(destination, name);
            if (File.Exists(path))
            {
                var targetFile = new FileInfo(target);
                if (targetFile.LinkTarget != null)
                {
                    if (PointsToSameEntry(new FileInfo(path), targetFile)) continue;
                    throw new IOException($"实例中的包文件链接指向其他位置：{target}");
                }
                CopyChanged(path, target, tracker);
            }
            else if (Directory.Exists(path))
            {
                var targetDirectory = new DirectoryInfo(target);
                if (targetDirectory.LinkTarget != null)
                {
                    if (PointsToSameEntry(new DirectoryInfo(path), targetDirectory)) continue;
                    throw new IOException($"实例中的包目录链接指向其他位置：{target}");
                }
                CopyDirectory(path, target, tracker);
            }
        }
        tracker.Report(force: true);
    }
    private static bool PointsToSameEntry(FileSystemInfo source, FileSystemInfo destination)
    {
        var target = destination.ResolveLinkTarget(true);
        if (target == null || !target.Exists) return false;
        var origin = source.ResolveLinkTarget(true) ?? source;
        return Path.TrimEndingDirectorySeparator(origin.FullName)
            .Equals(Path.TrimEndingDirectorySeparator(target.FullName), StringComparison.OrdinalIgnoreCase);
    }
    private static string ResolveDirectory(string path) { var info = new DirectoryInfo(Path.GetFullPath(path)); try { return info.ResolveLinkTarget(true)?.FullName.TrimEnd('\\') ?? info.FullName.TrimEnd('\\'); } catch { return info.FullName.TrimEnd('\\'); } }

    internal sealed record ResourcePackLink(string PackPath, string Target, bool IsDirectory);

    internal static (List<ResourcePackLink> NewLinks, List<string> AllowListTargets) PlanResourcePackLinks(
        string library, string instance, IEnumerable<string> names, IReadOnlyDictionary<string, string>? sharedTargets = null)
    {
        var directory = Path.Combine(instance, "resourcepacks");
        var newLinks = new List<ResourcePackLink>();
        var targets = new HashSet<string>(StringComparer.Ordinal);
        var dataVersion = ReadMinecraftDataVersion(instance);
        if (dataVersion == null && int.TryParse(ReadOptions(instance).GetValueOrDefault("version"), out var savedVersion))
            dataVersion = savedVersion;
        // Resource pack symlink validation first shipped in snapshot 23w31a.
        var checkAllowList = dataVersion is null or >= 3567;
        var allowList = Path.Combine(instance, "allowed_symlinks.txt");
        var rules = checkAllowList && File.Exists(allowList) ? File.ReadAllLines(allowList) : [];
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || Path.IsPathRooted(name) ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith(' ') || name.EndsWith('.'))
                throw new IOException($"资源包名称无效：{name}");
            var path = Path.Combine(directory, name);
            var pack = new FileInfo(path);
            var expectedTarget = sharedTargets?.GetValueOrDefault(name);
            var existingTarget = pack.LinkTarget;
            if (existingTarget != null)
            {
                var finalTarget = pack.ResolveLinkTarget(true);
                if (finalTarget == null || (!File.Exists(finalTarget.FullName) && !Directory.Exists(finalTarget.FullName)))
                    throw new IOException($"资源包“{name}”的链接已失效，请修复该链接后重试。");
            }
            if (File.Exists(path) || Directory.Exists(path))
            {
                if (expectedTarget != null && !string.Equals(ResourcePackSources.TargetPath(path), expectedTarget, StringComparison.OrdinalIgnoreCase))
                    throw new IOException($"资源包“{name}”的位置已被占用，请刷新后重试。");
                if (checkAllowList && existingTarget != null &&
                    !IsResourcePackLinkAllowed(rules, existingTarget))
                {
                    if (!Path.IsPathFullyQualified(existingTarget))
                        throw new IOException($"资源包“{name}”使用相对路径链接。请将它改为指向固定库中对应资源包的绝对路径链接，或在游戏的允许列表中配置该相对目标。");
                    targets.Add(existingTarget);
                }
                continue;
            }
            var source = expectedTarget ?? (string.IsNullOrWhiteSpace(library) ? "" : Path.GetFullPath(Path.Combine(library, name)));
            if (!string.IsNullOrEmpty(source))
            {
                var sourceInfo = new FileInfo(source);
                if (sourceInfo.LinkTarget != null && sourceInfo.ResolveLinkTarget(true) is { } linkedSource)
                    source = linkedSource.FullName;
            }
            var isDirectory = Directory.Exists(source);
            if (!isDirectory && !File.Exists(source))
                throw new FileNotFoundException($"实例和固定库都找不到资源包“{name}”。");
            if (checkAllowList && !IsResourcePackLinkAllowed(rules, source))
                targets.Add(source);
            newLinks.Add(new(path, source, isDirectory));
        }
        return (newLinks, targets.Order(StringComparer.Ordinal).ToList());
    }

    private static string ExactSymlinkRule(string target) =>
        @"[regex]\Q" + target.Replace(@"\E", @"\E\\E\Q", StringComparison.Ordinal) + @"\E";

    private static bool IsResourcePackLinkAllowed(IEnumerable<string> rules, string target)
    {
        foreach (var rule in rules)
        {
            if (rule == ExactSymlinkRule(target)) return true;
            if (rule.Length == 0 || rule[0] == '#') continue;
            var prefix = rule.StartsWith("[prefix]", StringComparison.Ordinal) ? rule[8..] : rule[0] == '[' ? null : rule;
            if (!string.IsNullOrEmpty(prefix) && target.StartsWith(prefix, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    internal static void ApplyResourcePackLinks(string instance, IReadOnlyList<ResourcePackLink> links, IReadOnlyList<string> approvedTargets,
        IReadOnlyDictionary<string, string> options)
    {
        var created = new List<ResourcePackLink>();
        var allowList = Path.Combine(instance, "allowed_symlinks.txt");
        var allowListExisted = File.Exists(allowList);
        var allowListUpdated = false;
        try
        {
            foreach (var link in links)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(link.PackPath)!);
                try
                {
                    if (link.IsDirectory) Directory.CreateSymbolicLink(link.PackPath, link.Target);
                    else File.CreateSymbolicLink(link.PackPath, link.Target);
                }
                catch (IOException ex) when ((ex.HResult & 0xFFFF) == 1314)
                {
                    throw new IOException("Windows 未授予创建符号链接的权限。请启用开发人员模式，或使用已有的资源包链接后重试。", ex);
                }
                created.Add(link);
            }
            if (approvedTargets.Count > 0)
            {
                if (new FileInfo(allowList).LinkTarget != null)
                    throw new IOException("allowed_symlinks.txt 本身是符号链接，请在它指向的文件里维护允许列表。");
                var original = allowListExisted ? File.ReadAllLines(allowList) : [];
                var missing = approvedTargets.Where(target => !IsResourcePackLinkAllowed(original, target)).Select(ExactSymlinkRule).ToArray();
                if (missing.Length > 0)
                {
                    var temporary = allowList + $".{Guid.NewGuid():N}.tmp";
                    try
                    {
                        File.WriteAllLines(temporary, original.Concat(missing), new UTF8Encoding(false));
                        CommitConfigFile(temporary, allowList, allowListExisted);
                        allowListUpdated = true;
                    }
                    finally { SettingsStore.DeleteTemporaryFile(temporary); }
                }
            }
            PatchOptions(instance, options);
        }
        catch
        {
            foreach (var link in created)
            {
                try
                {
                    if (new FileInfo(link.PackPath).LinkTarget != link.Target) continue;
                    if (link.IsDirectory) Directory.Delete(link.PackPath);
                    else File.Delete(link.PackPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Error("无法回滚资源包链接", ex); }
            }
            if (allowListUpdated)
            {
                try
                {
                    if (allowListExisted) File.Move(allowList + ".mcprofilestudio.bak", allowList, true);
                    else File.Delete(allowList);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Error("无法回滚资源包链接允许列表", ex); }
            }
            throw;
        }
    }
    private static void CopyDirectory(string source, string destination, LibraryMirrorTracker tracker)
    {
        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0 ||
            (Directory.Exists(destination) && (File.GetAttributes(destination) & FileAttributes.ReparsePoint) != 0))
            throw new IOException($"包内目录包含链接，无法安全复制：{source}");
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source)) CopyChanged(file, Path.Combine(destination, Path.GetFileName(file)), tracker);
        foreach (var dir in Directory.EnumerateDirectories(source)) CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)), tracker);
    }
    private static void CopyChanged(string source, string target, LibraryMirrorTracker tracker)
    {
        tracker.Visited();
        if (Path.GetFullPath(source).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return;
        var src = new FileInfo(source);
        var dst = new FileInfo(target);
        if (dst.Exists && dst.Length == src.Length && dst.LastWriteTimeUtc == src.LastWriteTimeUtc) return;
        var temporary = target + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(source, temporary);
            File.SetLastWriteTimeUtc(temporary, src.LastWriteTimeUtc);
            File.Move(temporary, target, true);
            tracker.Copied();
        }
        finally { SettingsStore.DeleteTemporaryFile(temporary); }
    }
    private sealed class LibraryMirrorTracker(IProgress<LibraryMirrorProgress>? progress)
    {
        private long entriesVisited;
        private long filesCopied;
        public void Visited() { entriesVisited++; if (entriesVisited % 256 == 0) Report(force: false); }
        public void Copied() => filesCopied++;
        public void Report(bool force) { if (force || entriesVisited % 256 == 0) progress?.Report(new LibraryMirrorProgress(entriesVisited, filesCopied)); }
    }
    private static void CopyChanged(string source, string target) { if (Path.GetFullPath(source).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return; var src = new FileInfo(source); var dst = new FileInfo(target); if (dst.Exists && dst.Length == src.Length && dst.LastWriteTimeUtc == src.LastWriteTimeUtc) return; File.Copy(source, target, true); File.SetLastWriteTimeUtc(target, src.LastWriteTimeUtc); }
    public static string ResourcePackValue(string instance, IEnumerable<PackItem> packs)
    {
        var retained = new List<string>();
        if (ReadOptions(instance).TryGetValue("resourcePacks", out var current))
            try { retained.AddRange((JsonSerializer.Deserialize<List<string>>(current) ?? []).Where(item => !item.StartsWith("file/", StringComparison.OrdinalIgnoreCase))); } catch { }
        if (!retained.Contains("vanilla", StringComparer.OrdinalIgnoreCase)) retained.Insert(0, "vanilla");
        retained.AddRange(packs.Where(pack => pack.Enabled).Reverse().Select(pack => "file/" + pack.Name));
        return JsonSerializer.Serialize(retained.Distinct(StringComparer.OrdinalIgnoreCase));
    }
    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
