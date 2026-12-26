using System.Buffers;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace McProfileStudio;

internal readonly record struct KeyRegistryIdentity(string Runtime, string Inputs, string? InitialOptions)
{
    public string CacheKey => InitialOptions == null ? WithoutOptionsKey : Inputs + "-" + InitialOptions;
    public string WithoutOptionsKey => Inputs;
}

internal sealed class KeyRegistryCache(string directory)
{
    private const int MaximumEntryBytes = 512_000;
    private static readonly string[] ConfigurationFolders = ["config", "defaultconfigs", "kubejs", "scripts", "moddata"];

    public static KeyRegistryIdentity? Identify(InstalledClientLaunch launch, CancellationToken cancellationToken)
    {
        if (launch.RegistryLibraries.Count == 0) return null;
        try
        {
            using var identity = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var contents = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
            try
            {
                void Add(string value) => identity.AppendData(Encoding.UTF8.GetBytes(value + '\0'));
                string HashFile(string path)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1,
                        FileOptions.SequentialScan);
                    int count;
                    while ((count = file.Read(buffer)) != 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        contents.AppendData(buffer, 0, count);
                    }
                    return Convert.ToHexString(contents.GetHashAndReset());
                }

                Add("registered-keys-v1");
                Add(launch.Loader);
                Add(launch.Version);
                Add(launch.DataVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
                foreach (var argument in launch.RegistryArguments) Add(argument);
                foreach (var (name, path) in launch.RegistryLibraries)
                {
                    Add(name);
                    Add(HashFile(path));
                }

                void AddFiles(string folder, string pattern)
                {
                    var path = Path.Combine(launch.Instance, folder);
                    if (!Directory.Exists(path)) return;
                    foreach (var file in EnumerateLocalFiles(path, pattern, cancellationToken).Order(StringComparer.Ordinal))
                    {
                        if (file.EndsWith(".mcprofilestudio.bak", StringComparison.OrdinalIgnoreCase)) continue;
                        Add(Path.GetRelativePath(launch.Instance, file));
                        Add(HashFile(file));
                    }

                }

                AddFiles("mods", "*.jar");
                var runtime = Convert.ToHexString(identity.GetHashAndReset());
                Add(runtime);
                foreach (var folder in ConfigurationFolders) AddFiles(folder, "*");
                var inputs = Convert.ToHexString(identity.GetHashAndReset());
                var initial = Path.Combine(launch.Instance, "options.txt");
                return new(runtime, inputs, File.Exists(initial) ? HashFile(initial) : null);
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("键位缓存无法核对实例文件：" + error.Message);
            return null;
        }
    }

    private static IEnumerable<string> EnumerateLocalFiles(string directory, string pattern, CancellationToken cancellationToken)
    {
        // Links can target files outside the pack and change independently.
        var pending = new Stack<string>();
        pending.Push(directory);
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        while (pending.TryPop(out var current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("实例包含链接目录。");
            foreach (var child in Directory.EnumerateDirectories(current, "*", options)) pending.Push(child);
            foreach (var file in Directory.EnumerateFiles(current, pattern, options))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("实例包含链接配置或 Mod 文件。");
                yield return file;
            }
        }
    }

    public Dictionary<string, string>? Read(KeyRegistryIdentity? identity)
    {
        if (identity == null) return null;
        try
        {
            var path = Path.Combine(directory, identity.Value.CacheKey + ".json");
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is <= 0 or > MaximumEntryBytes) return null;
            var snapshot = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(path));
            if (snapshot == null || !snapshot.ContainsKey("lang") || !snapshot.ContainsKey("key_key.jump")) return null;
            foreach (var (name, value) in snapshot)
                if (!ExternalKeyInitialization.IsRegistryOption(name, value)) return null;
            return snapshot;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Info("忽略不可用的键位缓存：" + error.Message);
            return null;
        }
    }

    public void Save(KeyRegistryIdentity before, KeyRegistryIdentity after, Dictionary<string, string> snapshot)
    {
        if (before.Runtime != after.Runtime) return;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot);
        if (bytes.Length > MaximumEntryBytes) return;
        var entries = new HashSet<string>(StringComparer.Ordinal) { before.CacheKey };
        if (before.InitialOptions == null) entries.Add(after.WithoutOptionsKey);
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var entry in entries)
            {
                var path = Path.Combine(directory, entry + ".json");
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temporary, bytes);
                    File.Move(temporary, path, true);
                }
                finally { SettingsStore.DeleteTemporaryFile(temporary); }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("无法保存键位缓存：" + error.Message);
        }
    }
}
