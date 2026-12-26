using System.IO;
using System.Windows;

namespace McProfileStudio;

public partial class MainWindow
{
    private string? externalKeyJava;

    private async Task InitializeAndApplyKeysAsync(string target)
    {
        EnsureMinecraftClientClosedBeforeApplying();
        target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        using var lease = ExternalKeyInitialization.ClaimInstance(target);
        var pending = CaptureKeyApplication(allowEmpty: true);
        var queued = pendingApplications.FirstOrDefault(item => item.Instance.Equals(target, StringComparison.OrdinalIgnoreCase));
        using var cancellation = new CancellationTokenSource();
        void StopInitialization(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = true;
            cancellation.Cancel();
            StatusText.Text = "正在结束客户端初始化…";
        }

        Closing += StopInitialization;
        try
        {
            InstalledClientLaunch launch;
            try { launch = await Task.Run(() => InstalledClientLaunch.Resolve(target), cancellation.Token); }
            catch (Exception error) when (error is IOException or InvalidOperationException or System.Text.Json.JsonException)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (pending.Edits.Count == 0 && pending.Profile?.ModBindings.Count is null or 0 &&
                    pending.Profile?.SemanticBindings.Count is null or 0)
                    ShowToast("无法自动初始化键位", error.Message, false, 5500);
                else if (AppDialog.Show(this, error.Message + "\n\n是否改为下次正常退出后自动应用？", "无法自动初始化键位",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    QueueApplication(item => item with { Keys = pending }, target);
                return;
            }
            cancellation.Token.ThrowIfCancellationRequested();
            StatusText.Text = "正在核对整合包键位缓存…";
            var cache = new KeyRegistryCache(Path.Combine(PendingDirectory, "key-registry-cache"));
            var (identity, snapshot) = await Task.Run(() =>
            {
                var fingerprint = KeyRegistryCache.Identify(launch, cancellation.Token);
                return (fingerprint, cache.Read(fingerprint));
            }, cancellation.Token);

            cancellation.Token.ThrowIfCancellationRequested();
            var cached = snapshot != null;
            if (snapshot == null)
            {
                externalKeyJava ??= FindExternalKeyJava(target);
                if (externalKeyJava == null) return;
                cancellation.Token.ThrowIfCancellationRequested();
                ApplyInstanceButton.Content = "正在读取 Mod 键位…";
                StatusText.Text = $"正在静默初始化 {Path.GetFileName(target)} 的键位，完成后会自动退出游戏。";
                snapshot = await ExternalKeyInitialization.ReadAsync(launch, externalKeyJava, cancellation.Token);
            }
            cancellation.Token.ThrowIfCancellationRequested();
            var (result, installed) = await Task.Run(() =>
            {
                var detected = MinecraftConfig.ScanMods(target);
                var changes = queued?.Keys is { } queuedKeys
                    ? ResolvePendingKeys(target, queuedKeys, snapshot, detected) : new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (name, value) in ResolvePendingKeys(target, pending, snapshot, detected)) changes[name] = value;
                var updatedIdentity = !cached && identity != null
                    ? KeyRegistryCache.Identify(launch, cancellation.Token) : null;
                if (identity is { } original && updatedIdentity is { } updated && original.Runtime != updated.Runtime)
                    throw new InvalidOperationException("读取期间 Minecraft 或 Mod 文件发生了变化，请重新读取键位。");
                cancellation.Token.ThrowIfCancellationRequested();
                EnsureMinecraftClientClosedBeforeApplying();
                var saved = ExternalKeyInitialization.Apply(launch, snapshot, changes);
                if (identity is { } before && updatedIdentity is { } after) cache.Save(before, after, snapshot);
                return (saved, detected);
            }, cancellation.Token);
            if (queued?.Keys != null && pendingApplications.Contains(queued))
                SavePendingApplications(pendingApplications.Select(item => item == queued ? item with { Keys = null } : item)
                    .Where(item => item.Keys != null || item.Mods != null).ToList());
            if (!string.IsNullOrWhiteSpace(instance) && string.Equals(target,
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(instance)), StringComparison.OrdinalIgnoreCase))
            {
                LoadKeyBindings(result, target, false, installed);
                RefreshSummary();
            }
            var keyCount = snapshot.Keys.Count(key => key.StartsWith("key_", StringComparison.Ordinal));
            StatusText.Text = cached ? $"已从整合包缓存加载 {keyCount} 条键位并应用当前方案。"
                : $"已读取 {keyCount} 条客户端键位并应用当前方案。";
            ShowToast("键位已初始化", $"{launch.Loader} {launch.Version} · {(cached ? "缓存命中" : "客户端读取")} · {keyCount} 条键位", true, 4500);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消键位初始化";
        }
        finally { Closing -= StopInitialization; }
    }

    private string? FindExternalKeyJava(string target)
    {
        var detected = InstalledClientLaunch.FindJava(target);
        if (detected != null) return detected;
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择用于外部读取的 JDK 21 java.exe",
            Filter = "Java 可执行文件|java.exe",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) != true) return null;
        if (!InstalledClientLaunch.IsJava21(picker.FileName))
            throw new InvalidOperationException("请选择完整的 JDK 21 中的 java.exe。");
        return picker.FileName;
    }
}
