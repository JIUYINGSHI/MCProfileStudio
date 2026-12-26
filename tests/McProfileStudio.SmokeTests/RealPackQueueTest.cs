using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using McProfileStudio;

internal static class RealPackQueueTest
{
    internal static void Run(string fixture)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { RunOnDispatcher(fixture); }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new InvalidOperationException("Real pack queue test failed.", failure);
    }

    private static void RunOnDispatcher(string fixture)
    {
        var instance = Path.GetFullPath(fixture);
        var test = Directory.CreateDirectory(Path.Combine(instance, "fangxu-queue-test")).FullName;
        var queueFile = Path.Combine(test, "pending-applications.json");
        var snapshot = Guid.NewGuid();
        var profile = Directory.CreateDirectory(Path.Combine(test, "pending-mod-config", snapshot.ToString("N"), "tweakeroo")).FullName;
        var tweakeroo = Path.Combine(instance, "config", "tweakeroo.json");
        const string optionName = "bundleDisplayRequireShift";
        var expected = !(JsonNode.Parse(File.ReadAllText(tweakeroo))?["Generic"]?[optionName]?.GetValue<bool>() ??
            throw new InvalidOperationException("The fixture must contain the Tweakeroo option."));
        var modOptions = new JsonObject { ["Generic"] = new JsonObject { [optionName] = expected } };
        File.WriteAllText(Path.Combine(profile, "tweakeroo.json"), modOptions.ToJsonString());
        var queued = DateTime.UtcNow;
        File.WriteAllText(queueFile, JsonSerializer.Serialize(new[]
        {
            new
            {
                Instance = instance, Since = queued,
                Keys = new { Edits = new Dictionary<string, string> { ["key_key.jump"] = "key.keyboard.j", ["key_key.attack"] = "key.mouse.4" } },
                Mods = new { SnapshotId = snapshot, ModId = "tweakeroo", Scopes = new[] { new CompatibilityScope { Id = "default", Name = "隔离测试" } } }
            }
        }));
        var app = new App();
        app.InitializeComponent();
        var window = new MainWindow(queueFile);
        var dispatcher = window.Dispatcher;
        var passed = false;
        var observer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        observer.Tick += (_, _) =>
        {
            using var status = JsonDocument.Parse(File.ReadAllText(queueFile));
            if (status.RootElement.GetArrayLength() == 0)
            {
                var keys = MinecraftConfig.ReadOptions(instance);
                var value = JsonNode.Parse(File.ReadAllText(tweakeroo))?["Generic"]?[optionName]?.GetValue<bool>();
                passed = keys.GetValueOrDefault("key_key.jump") == "key.keyboard.j" &&
                    keys.GetValueOrDefault("key_key.attack") == "key.mouse.4" && value == expected;
                Console.WriteLine($"Keybinding write and Tweakeroo {optionName}={value}: {(passed ? "PASS" : "FAIL")}");
                dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
            }
            else if (DateTime.UtcNow - queued > TimeSpan.FromMinutes(3))
                dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
        };
        observer.Start();
        Console.WriteLine("READY: both changes queued; close the isolated game normally.");
        Dispatcher.Run();
        observer.Stop();
        GC.KeepAlive(window);
        if (!passed) throw new InvalidOperationException("The queue did not apply both expected changes.");
    }
}
