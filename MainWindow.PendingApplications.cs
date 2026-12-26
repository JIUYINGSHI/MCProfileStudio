using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace McProfileStudio;

public partial class MainWindow
{
    private sealed record PendingModApplication(Guid SnapshotId, List<CompatibilityScope> Scopes, string? ModId)
    {
        internal string Root(string directory) => Path.Combine(directory, "pending-mod-config", SnapshotId.ToString("N"));
        internal string ScopeRoot(string directory, CompatibilityScope scope) =>
            scope.Id == "default" ? Root(directory) : Path.Combine(Root(directory), "_ranges", scope.Id);
    }

    private sealed record PendingKeyApplication(KeyProfile? Profile, Dictionary<string, string> Edits);
    private sealed record PendingApplication(string Instance, DateTime Since, PendingKeyApplication? Keys, PendingModApplication? Mods);
    private readonly string pendingApplicationFile;
    private string PendingDirectory => Path.GetDirectoryName(pendingApplicationFile)!;
    private List<PendingApplication> pendingApplications = [];

    private void InitializePendingApplications()
    {
        try
        {
            if (File.Exists(pendingApplicationFile))
                pendingApplications = JsonSerializer.Deserialize<List<PendingApplication>>(File.ReadAllText(pendingApplicationFile)) ?? [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Error("无法读取待应用队列", error);
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += CheckPendingApplications;
        timer.Start();
        Closed += (_, _) => { timer.Stop(); timer.Tick -= CheckPendingApplications; };
    }

    private void SavePendingApplications(List<PendingApplication> next)
    {
        Directory.CreateDirectory(PendingDirectory);
        WritePendingFile(pendingApplicationFile, JsonSerializer.Serialize(next));
        pendingApplications = next;
    }

    private static void WritePendingFile(string path, string content)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content);
            File.Move(temporary, path, true);
        }
        finally { SettingsStore.DeleteTemporaryFile(temporary); }
    }

    private PendingKeyApplication CaptureKeyApplication(bool allowEmpty = false)
    {
        settings.KeyProfiles.TryGetValue(settings.ActiveKeyProfile, out var profile);
        var saved = profile == null ? null : KeyProfileBindings.Merge(profile, []);
        var edits = allKeys.Where(key => key.Remember || key.Value != key.OriginalValue)
            .ToDictionary(key => key.OptionKey, key => key.Value, StringComparer.Ordinal);
        if (!allowEmpty && edits.Count == 0 && (saved == null || (saved.ModBindings.Count == 0 && saved.SemanticBindings.Count == 0)))
            throw new InvalidOperationException("请先选择有已保存键位的方案，或编辑要应用的键位。");
        return new PendingKeyApplication(saved, edits);
    }

    private void QueueKeyApplication_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(instance)) throw new InvalidOperationException("请先选择实例。");
            var keys = CaptureKeyApplication();
            QueueApplication(item => item with { Keys = keys });
        }
        catch (Exception error) { ShowToast("无法排队应用键位", error.Message, false, 5200); }
    }

    private void QueueModApplication(string? selectedModId = null)
    {
        PendingModApplication? snapshot = null;
        try
        {
            if (string.IsNullOrWhiteSpace(instance)) throw new InvalidOperationException("请先选择实例。");
            if (!Directory.Exists(ModConfigProfileBaseRoot)) throw new InvalidOperationException("请先保存要应用的 Mod 方案。");
            snapshot = new PendingModApplication(Guid.NewGuid(), EnsureModConfigScopes(settings.ActiveModConfigProfile).ToList(), selectedModId);
            CopyDirectory(ModConfigProfileBaseRoot, snapshot.Root(PendingDirectory));
            var previous = pendingApplications.FirstOrDefault(item => item.Instance.Equals(Path.GetFullPath(instance), StringComparison.OrdinalIgnoreCase));
            var captured = snapshot;
            QueueApplication(item => item with { Mods = captured });
            if (previous?.Mods is { } replaced) DeleteModConfigStagingDirectory(replaced.Root(PendingDirectory));
        }
        catch (Exception error)
        {
            if (snapshot != null) DeleteModConfigStagingDirectory(snapshot.Root(PendingDirectory));
            ShowToast("无法排队应用 Mod 配置", error.Message, false, 5200);
        }
    }

    private void QueueApplication(Func<PendingApplication, PendingApplication> update, string? targetInstance = null)
    {
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetInstance ?? instance));
        var queued = pendingApplications.FirstOrDefault(item => item.Instance.Equals(target, StringComparison.OrdinalIgnoreCase));
        var next = update((queued ?? new PendingApplication(target, DateTime.UtcNow, null, null)) with { Since = DateTime.UtcNow });
        SavePendingApplications([.. pendingApplications.Where(item => item != queued), next]);
        StatusText.Text = $"{Path.GetFileName(target)} · 等待游戏正常退出后自动应用";
        ShowToast("已安排下次退出后应用", $"保持方序运行。{Path.GetFileName(target)} 正常退出后会自动处理。", true, 4300);
    }

    private void CancelPendingApplication_Click(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(instance)) return;
        var target = Path.GetFullPath(instance);
        var queued = pendingApplications.FirstOrDefault(item => item.Instance.Equals(target, StringComparison.OrdinalIgnoreCase));
        if (queued == null) { ShowToast("当前实例没有待应用配置", "", false, 2800); return; }
        try
        {
            SavePendingApplications(pendingApplications.Where(item => item != queued).ToList());
            if (queued.Mods != null) DeleteModConfigStagingDirectory(queued.Mods.Root(PendingDirectory));
            StatusText.Text = "已取消当前实例的待应用配置";
        }
        catch (Exception error) { ShowToast("无法取消待应用", error.Message, false, 5200); }
    }

    internal static bool HasCompletedClientExit(string instance, DateTime since)
    {
        var log = Path.Combine(instance, "logs", "latest.log");
        if (!File.Exists(log) || File.GetLastWriteTimeUtc(log) <= since) return false;
        try
        {
            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.None);
            stream.Position = Math.Max(0, stream.Length - 262_144);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split('\n').Any(line => line.TrimEnd().EndsWith(": Stopping!", StringComparison.Ordinal)
                && (line.Contains("[Render thread/", StringComparison.Ordinal) || line.Contains("[Client thread/", StringComparison.Ordinal)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    private void CheckPendingApplications(object? sender, EventArgs e)
    {
        if (isApplying || pendingApplications.Count == 0) return;
        foreach (var queued in pendingApplications.ToArray())
        {
            if (!HasCompletedClientExit(queued.Instance, queued.Since)) continue;
            try { EnsureMinecraftClientClosedBeforeApplying(); }
            catch (InvalidOperationException) { return; }
            var remaining = queued with { Since = DateTime.UtcNow };
            try
            {
                if (queued.Keys != null)
                {
                    if (!MinecraftConfig.HasInitializedClientOptions(MinecraftConfig.ReadOptions(queued.Instance)))
                        throw new InvalidOperationException("Minecraft 尚未保存默认键位。下次进入控制设置并点「完成」，正常退出后会再试。");
                    MinecraftConfig.PatchInitializedKeyBindings(queued.Instance, ResolvePendingKeys(queued.Instance, queued.Keys));
                    remaining = remaining with { Keys = null };
                    ShowToast("键位已自动应用", Path.GetFileName(queued.Instance), true, 4000);
                }
            }
            catch (Exception error)
            {
                AppLog.Error("自动应用键位失败", error);
                ShowToast("自动应用键位失败", error.Message, false, 5200);
            }
            if (queued.Mods != null && ApplyModConfigProfile(queued.Mods.ModId, queued.Mods, queued.Instance))
                remaining = remaining with { Mods = null };
            try
            {
                var next = pendingApplications.Where(item => item != queued).ToList();
                if (remaining.Keys != null || remaining.Mods != null) next.Add(remaining);
                SavePendingApplications(next);
                if (queued.Mods != null && remaining.Mods == null) DeleteModConfigStagingDirectory(queued.Mods.Root(PendingDirectory));
            }
            catch (Exception error) { AppLog.Error("保存待应用结果失败", error); }
        }
    }

    private static Dictionary<string, string> ResolvePendingKeys(string target, PendingKeyApplication pending,
        IReadOnlyDictionary<string, string>? registered = null, Dictionary<string, ModInfo>? installed = null)
    {
        var changes = new Dictionary<string, string>(pending.Edits, StringComparer.Ordinal);
        if (pending.Profile == null) return changes;
        installed ??= MinecraftConfig.ScanMods(target);
        foreach (var name in (registered ?? MinecraftConfig.ReadOptions(target)).Keys.Where(key => key.StartsWith("key_", StringComparison.Ordinal)))
        {
            if (changes.ContainsKey(name)) continue;
            var owner = MinecraftConfig.MatchKeyToMod(name, installed);
            var translation = name[4..];
            var key = new KeyBindingItem
            {
                OptionKey = name, ModId = owner.Id,
                FunctionEnglish = owner.EnglishTranslations.GetValueOrDefault(translation, Humanize(name)),
                FunctionChinese = owner.ChineseTranslations.GetValueOrDefault(translation, "")
            };
            if (KeyProfileBindings.TryGet(pending.Profile, key, out var value)) changes[name] = value;
        }
        return changes;
    }

    private void SendLiveKeyApplication_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(instance)) throw new InvalidOperationException("请先选择实例。");
            if (!MinecraftConfig.DetectModIds(instance).Contains("fangxu_key_bridge"))
                throw new InvalidOperationException("请先安装对应的方序键位桥接 Mod：Fabric 1.21.1、Forge 1.20.1 或 NeoForge 1.21.1。");
            var pending = CaptureKeyApplication();
            var unique = (pending.Profile?.ModBindings.Values.SelectMany(group => group) ?? [])
                .GroupBy(pair => pair.Key, StringComparer.Ordinal)
                .Where(group => group.Select(pair => pair.Value).Distinct(StringComparer.Ordinal).Count() == 1)
                .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.Ordinal);
            foreach (var edit in pending.Edits) unique[edit.Key] = edit.Value;
            var values = unique.Where(pair => !pair.Key.Any(char.IsControl) && MinecraftKeyCodes.IsValid(pair.Value) && !pair.Value.Contains(':')).ToList();
            if (values.Count == 0) throw new InvalidOperationException("此测试版只接受普通键盘按键和鼠标按键。");
            WritePendingFile(Path.Combine(instance, "fangxu-keybindings.txt"),
                $"fangxu-keybindings-v1\nrequest={Guid.NewGuid():N}\n" + string.Join('\n', values.Select(pair => $"{pair.Key}\t{pair.Value}")) + "\n");
            ShowToast("已发送键位到游戏", "桥接 Mod 会在启动或运行中读取。生效结果写入 fangxu-keybindings.result.txt。", true, 5200);
        }
        catch (Exception error) { ShowToast("无法发送键位", error.Message, false, 5200); }
    }
}
