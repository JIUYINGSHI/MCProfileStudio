using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace McProfileStudio;

internal sealed record InstalledClientLaunch(string Instance, string Loader, string Version, int DataVersion, IReadOnlyList<string> Arguments)
{
    internal IReadOnlyList<(string Name, string Path)> RegistryLibraries { get; init; } = [];
    internal IReadOnlyList<string> RegistryArguments { get; init; } = [];

    public static InstalledClientLaunch Resolve(string instance)
    {
        instance = Path.TrimEndingDirectorySeparator(Path.GetFullPath(instance));
        var folder = new DirectoryInfo(instance);
        var root = folder.Parent?.Parent;
        if (!string.Equals(folder.Parent?.Name, "versions", StringComparison.OrdinalIgnoreCase) || root == null)
            throw new InvalidOperationException("请导入启动器的独立实例目录（.minecraft/versions 下包含版本 JSON 的文件夹）。");
        var libraries = Path.Combine(root.FullName, "libraries");
        var assets = Path.Combine(root.FullName, "assets");
        var profiles = new List<JsonObject>();
        var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? client = null;
        for (var name = folder.Name; !string.IsNullOrWhiteSpace(name);)
        {
            if (!resolved.Add(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
                throw new IOException("实例的版本继承配置无效。");
            var directory = Path.Combine(root.FullName, "versions", name);
            var path = Path.Combine(directory, name + ".json");
            if (!File.Exists(path)) throw new FileNotFoundException($"未找到已安装的版本配置 {name}.json。");
            var profile = JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new IOException("实例版本配置为空。");
            profiles.Insert(0, profile);
            var candidate = Path.Combine(directory, name + ".jar");
            if (File.Exists(candidate)) client = candidate;
            name = String(profile["inheritsFrom"]);
        }
        if (client == null) throw new IOException("实例没有已安装的 Minecraft 客户端 JAR。");

        var game = profiles.SelectMany(profile => ArgumentsFor(profile, "game")).ToList();
        var main = profiles.Select(profile => String(profile["mainClass"])).Last(value => value != null);
        string? GameValue(string name)
        {
            var index = game.LastIndexOf(name);
            return index >= 0 && index + 1 < game.Count ? game[index + 1] : null;
        }
        var loader = main switch
        {
            "net.fabricmc.loader.impl.launch.knot.KnotClient" => "Fabric",
            "cpw.mods.bootstraplauncher.BootstrapLauncher" when GameValue("--fml.neoForgeVersion") != null => "NeoForge",
            "cpw.mods.bootstraplauncher.BootstrapLauncher" when GameValue("--fml.forgeVersion") != null => "Forge",
            _ => throw new InvalidOperationException("此实例的加载器暂不支持从外部读取键位。")
        };
        if (loader != "Fabric" && GameValue("--launchTarget") is not ("forgeclient" or "neoforgeclient"))
            throw new InvalidOperationException("启动配置未指向 Minecraft 客户端。");
        var dataVersion = MinecraftConfig.ReadMinecraftDataVersion(Path.GetDirectoryName(client)!);
        var version = GameValue("--fml.mcVersion") ?? (dataVersion == 3955 ? "1.21.1" : null);
        if ((loader, version, dataVersion) is not (("Fabric" or "NeoForge"), "1.21.1", 3955)
            and not ("Forge", "1.20.1", 3465))
            throw new InvalidOperationException("外部读取支持 Fabric 1.21.1、Forge 1.20.1 和 NeoForge 1.21.1。");

        var assetIndex = profiles.Select(profile => String(profile["assetIndex"]?["id"]) ?? String(profile["assets"]))
            .LastOrDefault(value => value != null);
        if (assetIndex == null || !File.Exists(Path.Combine(assets, "indexes", assetIndex + ".json")))
            throw new IOException("实例的资源索引尚未安装。请先让启动器完成下载。");

        var classpath = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var profile in profiles)
            foreach (var library in profile["libraries"]?.AsArray().OfType<JsonObject>() ?? [])
            {
                if (!Allowed(library["rules"])) continue;
                var coordinate = String(library["name"])?.Split(':');
                if (coordinate is not { Length: 3 or 4 }) continue;
                var classifier = coordinate.Length == 4 ? coordinate[3] : "";
                if (classifier.StartsWith("natives-", StringComparison.Ordinal) &&
                    classifier != (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "natives-windows-arm64" : "natives-windows"))
                    continue;
                var relative = String(library["downloads"]?["artifact"]?["path"]) ??
                    $"{coordinate[0].Replace('.', '/')}/{coordinate[1]}/{coordinate[2]}/{coordinate[1]}-{coordinate[2]}{(classifier.Length > 0 ? "-" + classifier : "")}.jar";
                classpath[$"{coordinate[0]}:{coordinate[1]}:{classifier}"] = Path.Combine(libraries, relative);
            }

        var jvm = profiles.SelectMany(profile => ArgumentsFor(profile, "jvm")).ToList();
        var moduleIndex = jvm.LastIndexOf("-p");
        var modulePath = moduleIndex >= 0 ? jvm[moduleIndex + 1]
            .Replace("${library_directory}", libraries).Replace("${classpath_separator}", ";") : "";
        var modules = modulePath.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var jars = classpath.Values.Select(Path.GetFullPath).Where(path => !modules.Contains(path)).Append(client).Distinct().ToArray();
        var missing = jars.Concat(modules).FirstOrDefault(path => !File.Exists(path));
        if (missing != null) throw new IOException($"启动组件尚未安装：{Path.GetFileName(missing)}。请先让启动器完成下载。");

        var arguments = new List<string> { "-Xmx4G", "-Dfile.encoding=UTF-8", "-cp", string.Join(';', jars) };
        if (moduleIndex >= 0)
        {
            arguments.AddRange(["-p", modulePath]);
            for (var i = 0; i + 1 < jvm.Count; i++)
                if (jvm[i] is "--add-modules" or "--add-opens" or "--add-exports")
                    arguments.AddRange([jvm[i], jvm[++i]]);
            arguments.Add($"-DlibraryDirectory={libraries}");
            var ignoreList = jvm.LastOrDefault(item => item.StartsWith("-DignoreList=", StringComparison.Ordinal));
            if (ignoreList != null) arguments.Add(ignoreList.Replace("${version_name}", Path.GetFileNameWithoutExtension(client)));
            if (loader == "Forge") arguments.Add($"-DlegacyClassPath={string.Join(';', jars)}");
        }
        arguments.AddRange([main!, "--username", "FangxuScan", "--version", folder.Name, "--gameDir", instance,
            "--assetsDir", assets, "--assetIndex", assetIndex, "--uuid", "0c27abdcb09445c6a2278a3ed22a8045",
            "--accessToken", "0", "--userType", "legacy", "--versionType", "release", "--width", "480", "--height", "320"]);
        var registryArguments = new List<string> { main!, assetIndex };
        for (var i = 0; i + 1 < game.Count; i++)
            if (game[i] == "--launchTarget" || game[i].StartsWith("--fml.", StringComparison.Ordinal))
                registryArguments.AddRange([game[i], game[++i]]);
        arguments.AddRange(registryArguments.Skip(2));
        return new(instance, loader, version!, dataVersion!.Value, arguments)
        {
            RegistryArguments = registryArguments,
            RegistryLibraries = [
                .. jars.Where(path => !path.Equals(client, StringComparison.OrdinalIgnoreCase))
                    .Select(path => ("classpath/" + Path.GetRelativePath(libraries, path), path)),
                .. modules.Select(path => ("module/" + Path.GetRelativePath(libraries, path), path)),
                ("client.jar", client)
            ]
        };
    }

    internal static string? FindJava(string instance, int majorVersion = 21)
    {
        IEnumerable<string?> Homes()
        {
            yield return Environment.GetEnvironmentVariable("JAVA_HOME");
            foreach (var bin in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
                if (Path.IsPathFullyQualified(bin.Trim('"')) && Directory.Exists(bin.Trim('"')))
                    yield return Directory.GetParent(bin.Trim('"'))?.FullName;
            for (var parent = new DirectoryInfo(instance).Parent; parent != null; parent = parent.Parent)
                foreach (var folder in ChildHomes(Path.Combine(parent.FullName, "JDK")))
                    yield return folder;
            foreach (var vendor in new[] { "Java", "Eclipse Adoptium", "Microsoft", "BellSoft", "Zulu" })
                foreach (var folder in ChildHomes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), vendor)))
                    yield return folder;
        }
        return Homes().Where(home => !string.IsNullOrWhiteSpace(home)).Select(home => Path.Combine(home!, "bin", "java.exe"))
            .FirstOrDefault(path => IsJava(path, majorVersion));
    }

    internal static bool IsJava21(string path) => IsJava(path, 21);

    private static bool IsJava(string path, int majorVersion)
    {
        if (!Path.GetFileName(path).Equals("java.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return false;
        var home = Directory.GetParent(Path.GetDirectoryName(path)!)?.FullName;
        if (home == null || (majorVersion == 21 && !File.Exists(Path.Combine(home, "jmods", "jdk.jdi.jmod")))) return false;
        var release = Path.Combine(home, "release");
        return File.Exists(release) && Regex.IsMatch(File.ReadAllText(release), $"(?m)^JAVA_VERSION=\"{majorVersion}(?:[.\"]|$)");
    }

    private static IEnumerable<string> ChildHomes(string directory) => Directory.Exists(directory) ? Directory.EnumerateDirectories(directory) : [];
    private static string? String(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    private static IEnumerable<string> ArgumentsFor(JsonObject profile, string type) =>
        (profile["arguments"]?[type] as JsonArray ?? []).SelectMany(item => item switch
        {
            JsonValue scalar => new[] { String(scalar) },
            JsonObject conditional when Allowed(conditional["rules"]) => conditional["value"] is JsonArray list
                ? list.Select(String) : new[] { String(conditional["value"]) },
            _ => []
        }).OfType<string>();

    private static bool Allowed(JsonNode? rules)
    {
        if (rules is not JsonArray list) return true;
        var allowed = false;
        foreach (var item in list.OfType<JsonObject>())
        {
            if (item["features"] is JsonObject features && features.Any(pair => pair.Value?.GetValue<bool>() == true)) continue;
            if (String(item["os"]?["name"]) is { } name && name != "windows") continue;
            if (String(item["os"]?["arch"]) is { } architecture &&
                architecture != (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x86_64")) continue;
            if (String(item["os"]?["version"]) is { } version && !Regex.IsMatch(Environment.OSVersion.Version.ToString(), version)) continue;
            allowed = String(item["action"]) == "allow";
        }
        return allowed;
    }
}
