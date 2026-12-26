using System.IO;

namespace McProfileStudio;

internal static class ResourcePackSources
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    internal static List<PackItem> Combine(List<PackItem> shared, IEnumerable<PackItem> local)
    {
        var byPath = shared.ToLookup(pack => TargetPath(pack.FullPath), Names);
        foreach (var pack in local)
        {
            var matches = byPath[TargetPath(pack.FullPath)];
            var source = matches.FirstOrDefault(item => Names.Equals(item.Name, pack.Name)) ?? matches.FirstOrDefault();
            if (source != null)
            {
                if (source.InstanceFileName == null || Names.Equals(pack.Name, source.Name))
                    source.InstanceFileName = pack.Name;
                continue;
            }
            pack.IsInstancePack = true;
            pack.InstanceFileName = pack.Name;
            shared.Add(pack);
        }
        return shared;
    }

    internal static string TargetPath(string path)
    {
        var entry = new FileInfo(path);
        if (entry.LinkTarget != null && entry.ResolveLinkTarget(true) is { } target)
            return target.FullName;
        var parent = entry.Directory;
        if (parent?.LinkTarget != null && parent.ResolveLinkTarget(true) is { } link)
            return Path.Combine(link.FullName, entry.Name);
        return entry.FullName;
    }

    internal static (List<PackItem> OptionsOrder, List<MinecraftConfig.ResourcePackLink> Links, List<string> AllowListTargets)
        Plan(string instance, IEnumerable<PackItem> selected)
    {
        var directory = Path.Combine(instance, "resourcepacks");
        var optionsOrder = new List<PackItem>();
        var sharedTargets = new Dictionary<string, string>(Names);
        var used = new HashSet<string>(Names);
        foreach (var pack in selected)
        {
            var name = pack.Name;
            if (Path.GetFileName(name) != name || string.IsNullOrWhiteSpace(name) || name is "." or ".." ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith(' ') || name.EndsWith('.'))
                throw new IOException($"资源包名称无效：{name}");
            if (pack.IsInstancePack || string.IsNullOrEmpty(pack.FullPath))
            {
                var path = Path.Combine(directory, name);
                if (!File.Exists(path) && !Directory.Exists(path))
                    throw new FileNotFoundException($"当前实例找不到资源包“{name}”。");
                used.Add(name);
            }
            else
            {
                var target = TargetPath(pack.FullPath);
                if (!File.Exists(target) && !Directory.Exists(target))
                    throw new FileNotFoundException($"固定库找不到资源包“{name}”。");

                bool Available(string candidate)
                {
                    if (used.Contains(candidate)) return false;
                    var location = new FileInfo(Path.Combine(directory, candidate));
                    if (location.LinkTarget != null || File.Exists(location.FullName) || Directory.Exists(location.FullName))
                        return Names.Equals(TargetPath(location.FullName), target);
                    return true;
                }

                if (!Available(name))
                {
                    var existing = pack.InstanceFileName;
                    if (existing != null && Available(existing)) name = existing;
                    else
                    {
                        var extension = File.Exists(target) ? ".zip" : "";
                        var stem = extension.Length == 0 ? pack.Name : Path.GetFileNameWithoutExtension(pack.Name);
                        var prefix = "方序 - " + stem[..Math.Min(stem.Length, 100)];
                        name = prefix + extension;
                        for (var index = 2; !Available(name); index++)
                            name = $"{prefix} ({index}){extension}";
                    }
                }
                used.Add(name);
                sharedTargets.Add(name, target);
            }
            optionsOrder.Add(new PackItem { Name = name });
        }
        var (links, targets) = MinecraftConfig.PlanResourcePackLinks("", instance, optionsOrder.Select(pack => pack.Name), sharedTargets);
        return (optionsOrder, links, targets);
    }
}
