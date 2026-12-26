using McProfileStudio;
using System.Windows.Input;
using System.Text.Json.Nodes;

if (args is ["--exercise-real-pack-queue", var fixture])
{
    RealPackQueueTest.Run(fixture);
    return;
}

var root = Path.Combine(Path.GetTempPath(), "mcprofilestudio-smoke-" + Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(root);
    var queuedInstance = Path.Combine(root, "queued-instance");
    var logFile = Path.Combine(Directory.CreateDirectory(Path.Combine(queuedInstance, "logs")).FullName, "latest.log");
    var since = DateTime.UtcNow.AddSeconds(-2);
    File.WriteAllText(logFile, "[12:00:00] [Render thread/INFO]: Started");
    if (MainWindow.HasCompletedClientExit(queuedInstance, since))
        throw new Exception("An active or crashed run must not release queued writes.");
    File.WriteAllText(logFile, "[12:00:00] [Server thread/INFO]: Stopping!");
    if (MainWindow.HasCompletedClientExit(queuedInstance, since))
        throw new Exception("A standalone server stopping must not release queued writes.");
    File.WriteAllText(logFile, "[12:00:00] [Render thread/INFO] [minecraft/Minecraft]: Stopping!\n");
    using (File.Open(logFile, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        if (MainWindow.HasCompletedClientExit(queuedInstance, since))
            throw new Exception("A shutdown marker must wait for the client to close its log.");
    if (!MainWindow.HasCompletedClientExit(queuedInstance, since) ||
        MainWindow.HasCompletedClientExit(queuedInstance, DateTime.UtcNow.AddSeconds(2)))
        throw new Exception("Only a completed client exit after the request should release the queue.");
    Console.WriteLine("PASS: queued changes require a fresh, closed client shutdown log.");
    var existingModOptions = JsonNode.Parse("""{"Generic":{"bundleDisplayRequireShift":true,"unrelated":1}}""")!.AsObject();
    var queuedModOptions = JsonNode.Parse("""{"Generic":{"bundleDisplayRequireShift":false,"unrelated":false,"missing":true}}""")!.AsObject();
    if (!MainWindow.MergeCompatibleJson(existingModOptions, queuedModOptions, allowMissing: false) ||
        !JsonNode.DeepEquals(existingModOptions, JsonNode.Parse("""{"Generic":{"bundleDisplayRequireShift":false,"unrelated":1}}""")))
        throw new Exception("Mod migration must replace booleans in either state and preserve incompatible or unknown values.");
    Console.WriteLine("PASS: version-aware Mod config applies an actual boolean change.");
    var firstLaunch = Directory.CreateDirectory(Path.Combine(root, "first-launch-key-scheme")).FullName;
    var firstLaunchOptions = Path.Combine(firstLaunch, "options.txt");
    var firstLaunchBindings = new Dictionary<string, string>
    {
        ["key_key.jump"] = "key.keyboard.j",
        ["key_key.missing_mod_action"] = "key.keyboard.k"
    };
    foreach (var prior in new string?[] { null, "version:3955\nkey_key.jump:key.keyboard.space\n" })
    {
        if (prior != null) File.WriteAllText(firstLaunchOptions, prior);
        try
        {
            MinecraftConfig.PatchInitializedKeyBindings(firstLaunch, firstLaunchBindings);
            throw new Exception("A first-launch key scheme must wait for the game's defaults.");
        }
        catch (InvalidOperationException error) when (error.Message.Contains("主菜单", StringComparison.Ordinal)) { }
        if (File.Exists(firstLaunchOptions) != (prior != null) ||
            (prior != null && File.ReadAllText(firstLaunchOptions) != prior))
            throw new Exception("A failed first-launch attempt wrote options.txt.");
    }
    File.WriteAllText(firstLaunchOptions, "version:3955\nlang:zh_cn\nkey_key.jump:key.keyboard.space\nkey_key.forward:key.keyboard.w\n");
    MinecraftConfig.PatchInitializedKeyBindings(firstLaunch, firstLaunchBindings);
    var initializedOptions = MinecraftConfig.ReadOptions(firstLaunch);
    if (initializedOptions["key_key.jump"] != "key.keyboard.j" ||
        initializedOptions["key_key.forward"] != "key.keyboard.w" ||
        initializedOptions.ContainsKey("key_key.missing_mod_action"))
        throw new Exception("Applying after first launch must only patch registered keybindings.");
    Console.WriteLine("PASS: first-launch key schemes wait for generated options and preserve unselected or unregistered entries.");
    var inheritedClient = Directory.CreateDirectory(Path.Combine(root, "inherited-client")).FullName;
    File.WriteAllText(Path.Combine(inheritedClient, "options.txt"), "resourcePacks:[\"vanilla\"]\nkey_key.forward:key.keyboard.up\n");
    var inheritedLaunch = new InstalledClientLaunch(inheritedClient, "Fabric", "1.21.1", 3955, []);
    var registered = new Dictionary<string, string>
    {
        ["lang"] = "en_us", ["key_key.forward"] = "key.keyboard.w",
        ["key_key.jump"] = "key.keyboard.space", ["key_mod.action"] = "key.keyboard.k"
    };
    var appliedInherited = ExternalKeyInitialization.Apply(inheritedLaunch, registered, new Dictionary<string, string>
    {
        ["key_mod.action"] = "key.keyboard.l", ["key_mod.absent"] = "key.keyboard.j"
    });
    if (appliedInherited["version"] != "3955" || appliedInherited["key_mod.action"] != "key.keyboard.l" ||
        appliedInherited["key_key.forward"] != "key.keyboard.up" || appliedInherited["resourcePacks"] != "[\"vanilla\"]" ||
        appliedInherited.ContainsKey("key_mod.absent"))
        throw new Exception("External initialization must use inherited DataVersion and preserve unrelated options.");
    Console.WriteLine("PASS: externally registered bindings apply to an inherited instance without losing existing settings.");
    using (ExternalKeyInitialization.ClaimInstance(inheritedClient))
    {
        try
        {
            using var duplicate = ExternalKeyInitialization.ClaimInstance(inheritedClient);
            throw new Exception("The same instance must not launch a second background client.");
        }
        catch (InvalidOperationException error) when (error.Message.Contains("正在进行键位初始化", StringComparison.Ordinal)) { }
    }
    using (ExternalKeyInitialization.ClaimInstance(inheritedClient)) { }
    Console.WriteLine("PASS: a background scan holds an exclusive, reusable instance lease.");
    var registryRoot = Directory.CreateDirectory(Path.Combine(root, "registry")).FullName;
    var registryCache = new KeyRegistryCache(Path.Combine(registryRoot, "snapshots"));
    InstalledClientLaunch MakeRegistryFixture(string name)
    {
        var pack = Path.Combine(registryRoot, name);
        Directory.CreateDirectory(Path.Combine(pack, "mods"));
        Directory.CreateDirectory(Path.Combine(pack, "config"));
        File.WriteAllText(Path.Combine(pack, "mods", "example.jar"), "mod-a");
        File.WriteAllText(Path.Combine(pack, "config", "example.json"), """{"register":true}""");
        var client = Path.Combine(pack, name + ".jar");
        File.WriteAllText(client, "same client");
        return new InstalledClientLaunch(pack, "Fabric", "1.21.1", 3955, [])
        {
            RegistryLibraries = [("client.jar", client)],
            RegistryArguments = ["loader version 1"]
        };
    }
    var firstPack = MakeRegistryFixture("installed");
    var matchingPack = MakeRegistryFixture("renamed");
    var originalIdentity = KeyRegistryCache.Identify(firstPack, CancellationToken.None)!.Value;
    var sameIdentity = KeyRegistryCache.Identify(matchingPack, CancellationToken.None)!.Value;
    if (originalIdentity != sameIdentity) throw new Exception("The registry cache must be independent of instance path and name.");
    registryCache.Save(originalIdentity, originalIdentity, registered);
    if (registryCache.Read(sameIdentity)?["key_mod.action"] != "key.keyboard.k")
        throw new Exception("An identical pack must reuse the captured default keys.");
    var installedModFile = Path.Combine(matchingPack.Instance, "mods", "example.jar");
    var modTimestamp = File.GetLastWriteTimeUtc(installedModFile);
    File.WriteAllText(installedModFile, "mod-b");
    File.SetLastWriteTimeUtc(installedModFile, modTimestamp);
    if (registryCache.Read(KeyRegistryCache.Identify(matchingPack, CancellationToken.None)) != null)
        throw new Exception("Changing a JAR must invalidate the cache even if its size and mtime match.");
    File.WriteAllText(installedModFile, "mod-a");
    File.WriteAllText(Path.Combine(matchingPack.Instance, "config", "example.json"), """{"register":false}""");
    if (registryCache.Read(KeyRegistryCache.Identify(matchingPack, CancellationToken.None)) != null ||
        registryCache.Read(KeyRegistryCache.Identify(firstPack with { RegistryArguments = ["loader version 2"] }, CancellationToken.None)) != null)
        throw new Exception("Changed registration config or loader version must invalidate the registry cache.");
    File.WriteAllText(Path.Combine(registryRoot, "snapshots", sameIdentity.CacheKey + ".json"), "incomplete");
    if (registryCache.Read(sameIdentity) != null)
        throw new Exception("A corrupt key registry must fall back to a live read.");
    Console.WriteLine("PASS: registry cache hits across identical renamed packs and rejects changed Mods, config, loader and corrupt snapshots.");
    var bindingTest = Directory.CreateDirectory(Path.Combine(root, "mouse-bindings")).FullName;
    var side4 = MinecraftKeyCodes.FromWindowsSideButton(0x00010020);
    var side5 = MinecraftKeyCodes.FromWindowsSideButton(0x00020040);
    if (side4 != "key.mouse.4" || side5 != "key.mouse.5" ||
        MinecraftKeyCodes.FromMouseButton(MouseButton.XButton1) != side4 ||
        MinecraftKeyCodes.FromMouseButton(MouseButton.XButton2) != side5 ||
        MinecraftKeyCodes.ToMaliBinding(side4) != "BUTTON_4" || MinecraftKeyCodes.ToMaliBinding(side5) != "BUTTON_5")
        throw new Exception("Side mouse buttons must use the supported Minecraft and MaLiLib formats.");
    foreach (var (version, expected4, expected5) in new[] { (3955, side4, side5), (1343, "-97", "-96") })
    {
        File.WriteAllText(Path.Combine(bindingTest, "options.txt"), $"version:{version}\n");
        MinecraftConfig.PatchOptions(bindingTest, new Dictionary<string, string>
        {
            ["key_key.attack"] = side4, ["key_key.use"] = side5
        });
        var written = MinecraftConfig.ReadOptions(bindingTest);
        if (written["key_key.attack"] != expected4 || written["key_key.use"] != expected5 ||
            MinecraftKeyCodes.PhysicalKey(written["key_key.attack"]) != "鼠标 4" ||
            MinecraftKeyCodes.PhysicalKey(written["key_key.use"]) != "鼠标 5")
            throw new Exception("Side buttons must survive write/read and match the visual mouse keys on both option formats.");
    }
    Console.WriteLine("PASS: both side buttons round-trip through modern and legacy Minecraft options and MaLiLib key names.");

    var modHotkeys = JsonNode.Parse("""{"GenericHotkeys":{"freeCamera":{"keys":"C","settings":{"exclusive":true}}}}""")!.AsObject();
    MainWindow.StoreDiscoveredHotkeys(modHotkeys, "tweakeroo",
        new JsonObject { ["freeCamera"] = "LEFT_CONTROL,BUTTON_4", ["zoom"] = "BUTTON_5" });
    if (modHotkeys["Hotkeys"] != null ||
        modHotkeys["GenericHotkeys"]?["freeCamera"]?["keys"]?.GetValue<string>() != "LEFT_CONTROL,BUTTON_4" ||
        modHotkeys["GenericHotkeys"]?["freeCamera"]?["settings"]?["exclusive"]?.GetValue<bool>() != true ||
        modHotkeys["GenericHotkeys"]?["zoom"]?["keys"]?.GetValue<string>() != "BUTTON_5")
        throw new Exception("Discovered Mod shortcuts must be saved in their displayed category without losing settings.");
    Console.WriteLine("PASS: discovered Tweakeroo bindings save to GenericHotkeys and preserve activation settings.");
    var malformedConfig = Path.Combine(root, "duplicate-block.json");
    File.WriteAllText(malformedConfig, """{"blocks":{"minecraft:dirt":1,"minecraft:dirt":2}}""");
    if (MainWindow.TryReadEditableJsonObject(malformedConfig, out _))
        throw new Exception("Duplicate Mod configuration keys must be skipped.");
    File.WriteAllText(malformedConfig, """{"blocks":{"minecraft:dirt":1},"enabled":true}""");
    if (!MainWindow.TryReadEditableJsonObject(malformedConfig, out _))
        throw new Exception("Valid Mod configuration must still be editable.");
    Console.WriteLine("PASS: duplicate nested Mod configuration keys are isolated during folder import.");

    var mirrorSource = Path.Combine(root, "mirror-library");
    var mirrorInstance = Path.Combine(root, "mirror-instance");
    var mirrorTarget = Path.Combine(mirrorInstance, "resourcepacks");
    var sharedPack = Directory.CreateDirectory(Path.Combine(mirrorSource, "共享材质包")).FullName;
    var sharedLink = Path.Combine(Directory.CreateDirectory(mirrorTarget).FullName, "共享材质包");
    try
    {
        Directory.CreateSymbolicLink(sharedLink, sharedPack);
    }
    catch (IOException)
    {
        using var junction = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{sharedLink}\" \"{sharedPack}\"")
            { UseShellExecute = false, CreateNoWindow = true });
        junction!.WaitForExit();
        if (junction.ExitCode != 0) throw;
    }
    File.WriteAllText(Path.Combine(sharedPack, "pack.mcmeta"), "shared metadata");
    File.WriteAllText(Path.Combine(mirrorSource, "portable.zip"), "resource pack");
    File.WriteAllText(Path.Combine(mirrorInstance, "options.txt"), "version:3955\nkey_key.jump:key.keyboard.space\n");
    var selectedPacks = new[]
    {
        new PackItem { Name = "共享材质包" },
        new PackItem { Name = "portable.zip" }
    };
    MinecraftConfig.MirrorLibraryEntries(mirrorSource, mirrorTarget, selectedPacks.Select(pack => pack.Name), null);
    MinecraftConfig.PatchOptions(mirrorInstance, new Dictionary<string, string>
    {
        ["resourcePacks"] = MinecraftConfig.ResourcePackValue(mirrorInstance, selectedPacks)
    });
    var appliedOptions = MinecraftConfig.ReadOptions(mirrorInstance);
    if (Directory.ResolveLinkTarget(sharedLink, true)?.FullName != sharedPack ||
        File.ReadAllText(Path.Combine(sharedLink, "pack.mcmeta")) != "shared metadata" ||
        File.ReadAllText(Path.Combine(mirrorTarget, "portable.zip")) != "resource pack" ||
        !MinecraftConfig.ParseResourcePacks(appliedOptions["resourcePacks"]).SequenceEqual(new[] { "portable.zip", "共享材质包" }) ||
        appliedOptions["key_key.jump"] != "key.keyboard.space")
        throw new Exception("Resource pack application must preserve an existing shared link, copy other packs, and write the correct priority.");
    Console.WriteLine("PASS: apply resource pack order with an existing link to the fixed library.");
    var conflictingSource = Directory.CreateDirectory(Path.Combine(mirrorSource, "冲突材质包")).FullName;
    var conflictingLink = Path.Combine(mirrorTarget, "冲突材质包");
    Directory.Move(sharedLink, conflictingLink);
    File.WriteAllText(Path.Combine(conflictingSource, "pack.mcmeta"), "other pack");
    try
    {
        MinecraftConfig.MirrorLibraryEntries(mirrorSource, mirrorTarget, ["冲突材质包"], null);
        throw new Exception("A directory link to a different location must not be overwritten.");
    }
    catch (IOException error) when (error.Message.Contains(conflictingLink, StringComparison.Ordinal)) { }
    if (Directory.ResolveLinkTarget(conflictingLink, true)?.FullName != sharedPack ||
        File.ReadAllText(Path.Combine(sharedPack, "pack.mcmeta")) != "shared metadata")
        throw new Exception("A mismatched resource pack link or its target was modified.");
    Console.WriteLine("PASS: mismatched resource pack links and their targets are preserved.");

    var linkLibrary = Directory.CreateDirectory(Path.Combine(root, "E共享资源库")).FullName;
    var linkInstance = Directory.CreateDirectory(Path.Combine(root, "linked-instance")).FullName;
    var linkPackRoot = Directory.CreateDirectory(Path.Combine(linkInstance, "resourcepacks")).FullName;
    var sourceZip = Path.Combine(linkLibrary, "共享.zip");
    var sourceFolder = Directory.CreateDirectory(Path.Combine(linkLibrary, "共享目录")).FullName;
    File.WriteAllText(sourceZip, "original zip");
    File.WriteAllText(Path.Combine(sourceFolder, "pack.mcmeta"), "{}");
    var localZip = Path.Combine(linkPackRoot, "local.zip");
    File.WriteAllText(localZip, "instance copy");
    File.WriteAllText(Path.Combine(linkLibrary, "local.zip"), "fixed library copy");
    var allowList = Path.Combine(linkInstance, "allowed_symlinks.txt");
    File.WriteAllText(allowList, "# Original settings\n[prefix]X:\\another-library\\\n");
    var linkOptions = Path.Combine(linkInstance, "options.txt");
    File.WriteAllText(linkOptions, "version:3955\n");
    string[] names = ["共享目录", "local.zip", "共享.zip"];
    var linkPlan = MinecraftConfig.PlanResourcePackLinks(linkLibrary, linkInstance, names);
    if (linkPlan.NewLinks.Count != 2 || !linkPlan.AllowListTargets.ToHashSet().SetEquals([sourceFolder, sourceZip]))
        throw new Exception("Link plan must select only missing shared files and directories.");
    var linkChanges = new Dictionary<string, string>
    {
        ["resourcePacks"] = MinecraftConfig.ResourcePackValue(linkInstance, names.Select(name => new PackItem { Name = name }))
    };
    MinecraftConfig.ApplyResourcePackLinks(linkInstance, linkPlan.NewLinks, linkPlan.AllowListTargets, linkChanges);
    var storedRules = File.ReadAllLines(allowList);
    if (File.ResolveLinkTarget(Path.Combine(linkPackRoot, "共享.zip"), true)?.FullName != sourceZip ||
        Directory.ResolveLinkTarget(Path.Combine(linkPackRoot, "共享目录"), true)?.FullName != sourceFolder ||
        File.ReadAllText(localZip) != "instance copy" || storedRules.Length != 4 || storedRules[0] != "# Original settings" ||
        !storedRules[2..].All(rule => rule.StartsWith(@"[regex]\Q") && rule.Contains(@"\E\\E\Q")) ||
        !MinecraftConfig.ParseResourcePacks(MinecraftConfig.ReadOptions(linkInstance)["resourcePacks"]).SequenceEqual(names.Reverse()))
        throw new Exception("Resource packs must link to the fixed library, keep local content, and apply the requested priority.");
    var existingLinkPlan = MinecraftConfig.PlanResourcePackLinks(linkLibrary, linkInstance, names);
    if (existingLinkPlan.NewLinks.Count != 0 || existingLinkPlan.AllowListTargets.Count != 0)
        throw new Exception("Reapplying linked resource packs must reuse the links and existing allow-list entries.");
    Console.WriteLine("PASS: resource pack application creates and reuses ZIP and directory links, with exact allow-list rules.");

    var sharedSameName = Path.Combine(linkLibrary, "local.zip");
    List<PackItem> SharedCatalog() =>
    [
        new() { Name = "local.zip", FullPath = sharedSameName },
        new() { Name = "共享.zip", FullPath = sourceZip }
    ];
    var catalog = ResourcePackSources.Combine(SharedCatalog(),
    [
        new() { Name = "local.zip", FullPath = localZip },
        new() { Name = "共享.zip", FullPath = Path.Combine(linkPackRoot, "共享.zip") }
    ]);
    var instancePack = catalog.Single(pack => pack.IsInstancePack);
    var sharedPackWithSameName = catalog.Single(pack => !pack.IsInstancePack && pack.Name == instancePack.Name);
    var sharedLinkedPack = catalog.Single(pack => pack.Name == "共享.zip");
    if (catalog.Count != 3 || instancePack.ProfileId == sharedPackWithSameName.ProfileId || sharedLinkedPack.InstanceFileName != "共享.zip")
        throw new Exception("The two sources must retain distinct same-name packs and show existing shared links only once.");
    var mixed = ResourcePackSources.Plan(linkInstance, [sharedPackWithSameName, instancePack, sharedLinkedPack]);
    var alias = mixed.OptionsOrder[0].Name;
    var mixedOptions = new Dictionary<string, string> { ["resourcePacks"] = MinecraftConfig.ResourcePackValue(linkInstance, mixed.OptionsOrder) };
    MinecraftConfig.ApplyResourcePackLinks(linkInstance, mixed.Links, mixed.AllowListTargets, mixedOptions);
    if (mixed.Links.Single().Target != sharedSameName || alias == instancePack.Name ||
        File.ResolveLinkTarget(Path.Combine(linkPackRoot, alias), true)?.FullName != sharedSameName ||
        File.ReadAllText(localZip) != "instance copy" ||
        !MinecraftConfig.ParseResourcePacks(MinecraftConfig.ReadOptions(linkInstance)["resourcePacks"]).SequenceEqual(new[] { "共享.zip", "local.zip", alias }))
        throw new Exception("Applying both same-name packs must keep the instance pack and link the shared pack under a unique name.");
    var rescanned = ResourcePackSources.Combine(SharedCatalog(),
    [
        new() { Name = "local.zip", FullPath = localZip },
        new() { Name = alias, FullPath = Path.Combine(linkPackRoot, alias) }
    ]);
    var reapply = ResourcePackSources.Plan(linkInstance, rescanned.Where(pack => pack.Name == "local.zip"));
    if (rescanned.Count != 3 || reapply.OptionsOrder[0].Name != alias || reapply.Links.Count != 0)
        throw new Exception("Refreshing and reapplying a same-name shared pack must reuse its existing alias.");
    Console.WriteLine("PASS: mixed resource pack sources preserve priority and reuse existing links without replacing local packs.");

    var rollbackInstance = Directory.CreateDirectory(Path.Combine(root, "rollback-linked-instance")).FullName;
    var rollbackRules = Path.Combine(rollbackInstance, "allowed_symlinks.txt");
    File.WriteAllText(rollbackRules, "# Preserve this line");
    var rollbackPlan = MinecraftConfig.PlanResourcePackLinks(linkLibrary, rollbackInstance, ["共享.zip"]);
    try
    {
        MinecraftConfig.ApplyResourcePackLinks(rollbackInstance, rollbackPlan.NewLinks, rollbackPlan.AllowListTargets, linkChanges);
        throw new Exception("Application must fail when options.txt cannot be safely written.");
    }
    catch (InvalidOperationException) { }
    if (new FileInfo(rollbackPlan.NewLinks.Single().PackPath).LinkTarget != null ||
        File.ReadAllText(rollbackRules) != "# Preserve this line" || File.ReadAllText(sourceZip) != "original zip")
        throw new Exception("Failed application must roll back the new link and allow-list change.");
    Console.WriteLine("PASS: a failed options write rolls back newly created resource pack links and allow-list entries.");

    var iris = Path.Combine(root, "config", "iris.properties");
    const string shader = "♻️✨️👍Photon 测试.zip";
    MinecraftConfig.PatchJavaProperty(iris, "shaderPack", shader, true);
    MinecraftConfig.PatchJavaProperty(iris, "enableShaders", "true", true);
    var text = File.ReadAllText(iris);
    if (!text.Contains("shaderPack=\\u", StringComparison.Ordinal)) throw new Exception("Unicode shader name was not escaped.");
    if (!text.Contains("enableShaders=true", StringComparison.Ordinal)) throw new Exception("Iris was not enabled.");
    if (MinecraftConfig.ReadShaderSelection(root) != shader) throw new Exception("Shader selection did not round-trip.");
    var availableShader = new PackItem { Name = shader };
    if (!ReferenceEquals(MinecraftConfig.FindShaderPack([availableShader], MinecraftConfig.EncodeJavaPropertyValue(shader)), availableShader))
        throw new Exception("A saved shader draft with Java escapes did not resolve to its literal filename.");

    File.AppendAllText(iris, "colorSpace=SRGB\n");
    MinecraftConfig.PatchJavaProperty(iris, "enableShaders", "false", true);
    text = File.ReadAllText(iris);
    if (!text.Contains("colorSpace=SRGB", StringComparison.Ordinal)) throw new Exception("Existing Iris settings were not preserved.");
    if (!File.Exists(iris + ".mcprofilestudio.bak")) throw new Exception("Iris backup was not created.");
    Console.WriteLine("PASS: Iris property create, escape, preserve, backup, and read-back.");

    var oculus = Path.Combine(root, "config", "oculus.properties");
    var previousOculus = " shaderPack : old.zip\nshaderPack=duplicate.zip\nenableShaders false\nother=kept\\\n  together\n";
    File.WriteAllText(oculus, previousOculus);
    const string edgeCaseName = @" leading\u0041.zip ";
    MinecraftConfig.PatchJavaProperties(oculus, new Dictionary<string, string> { ["shaderPack"] = edgeCaseName, ["enableShaders"] = "true" });
    if (MinecraftConfig.ReadJavaProperty(oculus, "shaderPack") != edgeCaseName ||
        MinecraftConfig.ReadJavaProperty(oculus, "enableShaders") != "true" ||
        MinecraftConfig.ReadJavaProperty(oculus, "other") != "kepttogether" ||
        File.ReadAllText(oculus + ".mcprofilestudio.bak") != previousOculus ||
        File.ReadLines(oculus).Count(line => line.Contains("shaderPack")) != 1)
        throw new Exception("Oculus properties did not round-trip, remove duplicates, or preserve the original backup.");
    Console.WriteLine("PASS: Oculus updates both properties atomically and preserves Java property escapes and unrelated settings.");

    var localState = Path.Combine(root, "app-state");
    var localProfiles = Path.Combine(localState, "mod-config-profiles");
    var localLibrary = Path.Combine(root, "local-resourcepacks");
    Directory.CreateDirectory(localProfiles);
    Directory.CreateDirectory(localLibrary);
    File.WriteAllText(Path.Combine(localProfiles, "old.json"), "{}");
    File.WriteAllText(Path.Combine(localLibrary, "shared.zip"), "original");
    var archive = Path.Combine(root, "restore.zip");
    using (var zip = System.IO.Compression.ZipFile.Open(archive, System.IO.Compression.ZipArchiveMode.Create))
    {
        foreach (var (name, contents) in new Dictionary<string, string>
        {
            ["manifest.json"] = """{"app":"MC Profile Studio","schema":1}""",
            ["settings.json"] = """{"PackLibrary":"Z:\\old-computer","SelectedShader":"cloud.zip"}""",
            ["mod-config-profiles/new.json"] = "{}",
            ["libraries/resourcepacks/shared.zip"] = "replacement",
            ["libraries/resourcepacks/new.zip"] = "new"
        })
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(contents);
        }
    }
    var localSettings = new AppSettings { WebDavUsername = "local-user" };
    try
    {
        CloudBackupService.Restore(archive, localSettings, localLibrary, null, localState, _ => throw new IOException("simulated settings commit failure"));
        throw new Exception("Cloud restore swallowed a settings commit failure.");
    }
    catch (IOException ex) when (ex.InnerException?.Message == "simulated settings commit failure") { }
    if (!File.Exists(Path.Combine(localProfiles, "old.json")) || File.Exists(Path.Combine(localProfiles, "new.json")) ||
        File.ReadAllText(Path.Combine(localLibrary, "shared.zip")) != "original" ||
        File.Exists(Path.Combine(localLibrary, "new.zip")))
        throw new Exception("Cloud restore did not roll back configuration and fixed library files.");
    AppSettings? restoredSettings = null;
    CloudBackupService.Restore(archive, localSettings, localLibrary, null, localState, value => restoredSettings = value);
    if (restoredSettings?.PackLibrary != localLibrary || restoredSettings.WebDavUsername != "local-user" ||
        File.Exists(Path.Combine(localProfiles, "old.json")) || !File.Exists(Path.Combine(localProfiles, "new.json")) ||
        File.ReadAllText(Path.Combine(localLibrary, "shared.zip")) != "replacement")
        throw new Exception("Cloud restore did not commit the selected local library and cloud profiles.");
    Console.WriteLine("PASS: cloud restore rolls back failed commits and uses the destination computer's library.");

    var instance = Path.Combine(root, "fixture-instance");
    var mods = Path.Combine(instance, "mods");
    Directory.CreateDirectory(mods);
    WriteArchiveEntry(Path.Combine(mods, "oculus-named-library.jar"), "META-INF/mods.toml",
        "[[mods]]\nmodId=\"shader_addon\"\n[[dependencies.shader_addon]]\nmodId=\"oculus\"\n");
    var installedMods = MinecraftConfig.DetectModIds(instance);
    if (!installedMods.Contains("shader_addon") || installedMods.Contains("oculus"))
        throw new Exception("A dependency or filename was treated as an installed shader mod.");
    WriteArchiveEntry(Path.Combine(instance, "secondary.jar"), "version.json", """{"world_version":3700}""");
    WriteArchiveEntry(Path.Combine(instance, "fixture-instance.jar"), "version.json", """{"world_version":3955}""");
    var options = Path.Combine(instance, "options.txt");
    MinecraftConfig.PatchOptions(instance, new Dictionary<string, string> { ["key_key.jump"] = "key.keyboard.space" });
    if (MinecraftConfig.ReadOptionsFile(options)["version"] != "3955")
        throw new Exception("First application did not select the instance's client DataVersion.");
    const string incompatibleOptions = "version:3700\nkey_key.jump:key.keyboard.z\n";
    File.WriteAllText(options, incompatibleOptions);
    try
    {
        MinecraftConfig.PatchOptions(instance, new Dictionary<string, string> { ["key_key.jump"] = "key.keyboard.space" });
        throw new Exception("An unmigrated options.txt was overwritten.");
    }
    catch (InvalidOperationException ex) when (ex.Message.Contains("仍属于另一个 Minecraft 版本")) { }
    if (File.ReadAllText(options) != incompatibleOptions) throw new Exception("Failed application changed existing options.");
    Console.WriteLine("PASS: first-launch options use the matching JAR, stale options stay intact, and dependency IDs are ignored.");

    static void WriteArchiveEntry(string path, string entry, string contents)
    {
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
        writer.Write(contents);
    }

    var pack = Path.Combine(root, "CnBannerPack");
    Directory.CreateDirectory(Path.Combine(pack, "assets", "minecraft", "font"));
    Directory.CreateDirectory(Path.Combine(pack, "assets", "minecraft", "textures", "font"));
    File.WriteAllText(Path.Combine(pack, "pack.mcmeta"), "{\"pack\":{\"pack_format\":34,\"description\":{\"text\":\"\\n\\u09de\\u09e4\",\"color\":\"white\"}}}");
    File.WriteAllText(Path.Combine(pack, "selected_banner.banner-manifest.json"), "{\"id\":\"selected_banner\",\"characters\":\"\\u09de\\u09e4\",\"codePoints\":[\"U+09DE\",\"U+09E4\"]}");
    File.WriteAllText(Path.Combine(pack, "assets", "minecraft", "font", "default.json"), "{\"providers\":[{\"type\":\"bitmap\",\"file\":\"minecraft:font/left.png\",\"height\":34,\"ascent\":30,\"chars\":[\"\\u09de\"]},{\"type\":\"bitmap\",\"file\":\"minecraft:font/right.png\",\"height\":34,\"ascent\":30,\"chars\":[\"\\u09e4\"]}]}");
    var onePixelPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M/wHwAF/gL+3MxZ5wAAAABJRU5ErkJggg==");
    File.WriteAllBytes(Path.Combine(pack, "assets", "minecraft", "textures", "font", "left.png"), onePixelPng);
    File.WriteAllBytes(Path.Combine(pack, "assets", "minecraft", "textures", "font", "right.png"), onePixelPng);
    var generatedBanner = PackBannerGenerator.GetOrCreate(pack);
    if (string.IsNullOrWhiteSpace(generatedBanner) || !File.Exists(generatedBanner) || new FileInfo(generatedBanner).Length == 0) throw new Exception("Cn manifest banner was not rendered.");
    Console.WriteLine("PASS: Cn bitmap banner characters declared by a manifest are rendered.");

    Exception? formattingFailure = null;
    var formattingThread = new Thread(() =>
    {
        try
        {
            var formattedName = new MinecraftTextBlock { Foreground = System.Windows.Media.Brushes.White, MinecraftText = "§c红色 §l粗体 §n下划线 §o斜体 §r重置" };
            var runs = formattedName.Inlines.OfType<System.Windows.Documents.Run>().ToList();
            if (runs.Count < 5 || runs.Any(run => run.Text.Contains('§'))) throw new Exception("Minecraft formatting markers leaked into the rendered pack name.");
            if (runs.All(run => run.FontWeight != System.Windows.FontWeights.Bold)) throw new Exception("Minecraft bold formatting was not rendered.");
            if (runs.All(run => run.FontStyle != System.Windows.FontStyles.Italic)) throw new Exception("Minecraft italic formatting was not rendered.");
            if (runs.All(run => run.TextDecorations.Count == 0)) throw new Exception("Minecraft underline formatting was not rendered.");
        }
        catch (Exception ex) { formattingFailure = ex; }
    });
    formattingThread.IsBackground = true; formattingThread.SetApartmentState(ApartmentState.STA); formattingThread.Start(); formattingThread.Join();
    if (formattingFailure != null) throw formattingFailure;
    Console.WriteLine("PASS: Minecraft section-sign colors and styles are rendered without showing control codes.");

    foreach (var actualPack in args.Where(path => Directory.Exists(path) || File.Exists(path)))
    {
        var actualBanner = PackBannerGenerator.GetOrCreate(actualPack);
        if (string.IsNullOrWhiteSpace(actualBanner) || !File.Exists(actualBanner) || new FileInfo(actualBanner).Length == 0) throw new Exception($"Installed banner did not render: {actualPack}");
        Console.WriteLine("PASS: Installed banner rendered: " + Path.GetFileName(actualPack));
    }
}
finally
{
    if (Directory.Exists(root)) Directory.Delete(root, true);
}
