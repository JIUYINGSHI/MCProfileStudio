using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace McProfileStudio;

public partial class MainWindow
{
    private bool modConfigProfileDirty;
    private sealed record ModConfigDefinition(string Id, string ChineseName, string EnglishName, string RelativePath, string PrimaryJson, string[] Aliases)
    {
        public string DisplayName => string.IsNullOrWhiteSpace(ChineseName) || ChineseName.Equals(EnglishName, StringComparison.OrdinalIgnoreCase) ? EnglishName : $"{ChineseName} / {EnglishName}";
    }

    private sealed class ModConfigDraft
    {
        public required ModConfigDefinition Definition { get; init; }
        public required string SourcePath { get; init; }
        public JsonObject? Json { get; set; }
        public List<string> ConfigFiles { get; } = [];
        public bool IsReadOnlyFormat { get; set; }
        public bool IsAutoDiscovered { get; set; }
        public List<string> DiscoveredHotkeys { get; } = [];
        public JsonObject HotkeyOverrides { get; } = new();
        public List<DiscoveredBooleanOption> DiscoveredOptions { get; } = [];
        public Dictionary<string, bool> BooleanOverrides { get; } = new(StringComparer.OrdinalIgnoreCase);
        public CarpetRuleCatalog? CarpetRules { get; set; }
        public bool IsDetected { get; set; }
        public override string ToString() => Definition.DisplayName;
    }

    private sealed record DiscoveredBooleanOption(string Category, string Key);
    private sealed class ModConfigProfileManifest
    {
        public int FormatVersion { get; set; } = 2;
        public string MinecraftVersion { get; set; } = "";
        public string Loader { get; set; } = "";
        public Dictionary<string, ModConfigProfileMod> Mods { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
    private sealed class ModConfigProfileMod
    {
        public string ModId { get; set; } = "";
        public string ModVersion { get; set; } = "";
        public string Loader { get; set; } = "";
        public string MinecraftVersion { get; set; } = "";
    }
    private sealed record LocalizedConfigChoice(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly ModConfigDefinition[] SupportedModConfigs =
    [
        new("inventoryprofilesnext", "一键背包整理 Next", "Inventory Profiles Next", "config/inventoryprofilesnext", "inventoryprofiles.json", ["inventoryprofilesnext", "inventory-profiles-next", "libipn"]),
        new("tweakeroo", "推客工坊", "Tweakeroo", "config/tweakeroo.json", "", ["tweakeroo"]),
        new("litematica", "投影", "Litematica", "config/litematica.json", "", ["litematica"]),
        new("tweakermore", "更多功能", "TweakerMore", "config/tweakermore.json", "", ["tweakermore"]),
        new("itemscroller", "物品滚轮", "Item Scroller", "config/itemscroller.json", "", ["itemscroller"]),
        new("minihud", "迷你信息显示", "MiniHUD", "config/minihud.json", "", ["minihud"]),
        new("malilib", "MaLiLib 前置", "MaLiLib", "config/malilib.json", "", ["malilib"])
    ];
    private static readonly HashSet<string> SupportedConfigExtensions = new(StringComparer.OrdinalIgnoreCase) { ".json", ".json5", ".toml", ".yml", ".yaml", ".properties", ".conf", ".cfg" };
    private static readonly Dictionary<string, string> ConfigCategoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Generic"] = "通用", ["GenericHotkeys"] = "通用快捷键", ["Fixes"] = "修复项", ["Lists"] = "列表", ["TweakToggles"] = "功能开关", ["TweakHotkeys"] = "功能快捷键", ["DisableToggles"] = "禁用项", ["DisableHotkeys"] = "禁用快捷键", ["Internal"] = "内部设置", ["Features"] = "功能", ["ModSettings"] = "Mod 设置", ["GuiSettings"] = "界面设置", ["LockedSlotsSettings"] = "锁定槽位", ["AutoRefillSettings"] = "自动补货", ["EditProfiles"] = "配置档案", ["Visuals"] = "视觉", ["Hotkeys"] = "快捷键"
    };
    private static readonly Dictionary<string, string> GenericConfigTerms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["general"]="通用", ["client"]="客户端", ["server"]="服务端", ["common"]="公共", ["advanced"]="高级", ["internal"]="内部",
        ["show"]="显示", ["hide"]="隐藏", ["enable"]="启用", ["enabled"]="启用", ["disable"]="禁用", ["disabled"]="禁用",
        ["default"]="默认", ["global"]="全局", ["local"]="本地", ["more"]="更多", ["in"]="在", ["game"]="游戏内",
        ["name"]="名称", ["names"]="名称", ["tooltip"]="提示框", ["tooltips"]="提示框", ["color"]="颜色", ["colors"]="颜色",
        ["text"]="文本", ["value"]="数值", ["error"]="错误", ["branch"]="分支", ["version"]="版本", ["config"]="配置",
        ["block"]="方块", ["item"]="物品", ["entity"]="实体", ["loot"]="掉落物", ["modifier"]="修改器", ["modifiers"]="修改器",
        ["unbounded"]="未绑定", ["log"]="记录", ["statistics"]="统计信息", ["rendering"]="渲染", ["performance"]="性能", ["debug"]="调试",
        ["blacklist"]="黑名单", ["whitelist"]="白名单", ["range"]="范围", ["distance"]="距离", ["speed"]="速度", ["limit"]="限制",
        ["count"]="数量", ["size"]="大小", ["width"]="宽度", ["height"]="高度", ["opacity"]="透明度", ["scale"]="缩放",
        ["mode"]="模式", ["interval"]="间隔", ["delay"]="延迟", ["duration"]="持续时间", ["chance"]="概率", ["radius"]="半径",
        ["volume"]="音量", ["sound"]="声音", ["particle"]="粒子", ["particles"]="粒子", ["inventory"]="物品栏", ["search"]="搜索",
        ["display"]="显示", ["filter"]="过滤器", ["filters"]="过滤器", ["category"]="分类", ["categories"]="分类", ["gui"]="界面",
        ["max"]="最大", ["maximum"]="最大", ["min"]="最小", ["minimum"]="最小", ["type"]="类型", ["types"]="类型", ["id"]="标识",
        ["key"]="按键", ["keys"]="按键", ["hotkey"]="快捷键", ["hotkeys"]="快捷键", ["setting"]="设置", ["settings"]="设置",
        ["list"]="列表", ["include"]="包含", ["exclude"]="排除", ["ignored"]="忽略", ["ignore"]="忽略", ["required"]="必需",
        ["final"]="最终", ["data"]="数据", ["override"]="覆盖", ["overrides"]="覆盖", ["modify"]="修改", ["amount"]="数量",
        ["rate"]="速率", ["input"]="输入", ["output"]="输出", ["transfer"]="传输", ["protection"]="保护", ["policy"]="策略",
        ["progress"]="进度", ["placement"]="放置", ["component"]="组件", ["components"]="组件", ["sub"]="子项", ["main"]="主要",
        ["player"]="玩家", ["slot"]="槽位", ["slots"]="槽位", ["storage"]="存储", ["capacity"]="容量", ["stack"]="堆叠",
        ["render"]="渲染", ["fast"]="快速", ["auto"]="自动", ["batch"]="批量", ["order"]="顺序", ["sort"]="排序",
        ["use"]="使用", ["only"]="仅", ["always"]="始终", ["allow"]="允许", ["match"]="匹配", ["custom"]="自定义",
        ["icon"]="图标", ["icons"]="图标", ["button"]="按钮", ["menu"]="菜单", ["screen"]="屏幕", ["overlay"]="覆盖层",
        ["hud"]="信息显示", ["camera"]="镜头", ["model"]="模型", ["recipe"]="配方", ["crafting"]="合成", ["machine"]="机器",
        ["energy"]="能量", ["fluid"]="流体", ["fuel"]="燃料", ["buffer"]="缓冲区", ["pattern"]="样板", ["provider"]="供应器",
        ["world"]="世界", ["chunk"]="区块", ["light"]="光照", ["night"]="夜晚", ["fog"]="雾效", ["cave"]="洞穴",
        ["mob"]="生物", ["villager"]="村民", ["growth"]="生长", ["crop"]="作物", ["harvest"]="收获", ["spawner"]="刷怪笼",
        ["armor"]="护甲", ["potion"]="药水", ["effect"]="效果", ["status"]="状态", ["info"]="信息", ["warning"]="警告",
        ["click"]="点击", ["hold"]="按住", ["scroll"]="滚动", ["switch"]="切换", ["swap"]="交换", ["open"]="打开",
        ["left"]="左", ["right"]="右", ["top"]="顶部", ["bottom"]="底部", ["horizontal"]="水平", ["vertical"]="垂直",
        ["offset"]="偏移", ["rotation"]="旋转", ["pitch"]="俯仰", ["face"]="朝向", ["reach"]="触及距离", ["threshold"]="阈值",
        ["tick"]="刻", ["ticks"]="刻", ["frame"]="帧", ["frames"]="帧", ["periodic"]="周期性", ["consumption"]="消耗",
        ["fill"]="填充", ["refill"]="补货", ["restock"]="补货", ["preview"]="预览", ["profile"]="配置方案", ["preset"]="预设",
        ["selective"]="选择性", ["accurate"]="精确", ["free"]="自由", ["access"]="访问", ["from"]="来自", ["to"]="至",
        ["on"]="在", ["per"]="每", ["for"]="用于", ["other"]="其他", ["first"]="首个", ["previous"]="上一个",
        ["none"]="无", ["all"]="全部", ["has"]="具有", ["properties"]="属性", ["property"]="属性", ["class"]="类别",
        ["break"]="破坏", ["breaking"]="破坏", ["fly"]="飞行", ["sneak"]="潜行", ["attack"]="攻击", ["hand"]="手部",
        ["wireless"]="无线", ["culling"]="剔除", ["sync"]="同步", ["tag"]="标签", ["tags"]="标签", ["tier"]="等级",
        ["grid"]="网格", ["node"]="节点", ["tile"]="方块实体", ["sign"]="告示牌", ["recipes"]="配方"
        , ["generation"]="生成", ["generate"]="生成", ["force"]="强制", ["side"]="侧", ["message"]="消息", ["messages"]="消息",
        ["animation"]="动画", ["animal"]="动物", ["overall"]="整体", ["source"]="来源", ["chemical"]="化学品", ["wind"]="风",
        ["heavy"]="强", ["surface"]="表面", ["sky"]="天空", ["ocean"]="海洋", ["beach"]="海滩", ["rain"]="雨",
        ["fading"]="淡出", ["fade"]="淡出", ["based"]="基于", ["start"]="开始", ["end"]="结束", ["number"]="数量",
        ["continuous"]="连续", ["column"]="列", ["columns"]="列", ["row"]="行", ["rows"]="行", ["container"]="容器",
        ["move"]="移动", ["recorded"]="已记录", ["implicit"]="隐式", ["counts"]="计数", ["super"]="上级", ["hard"]="严格",
        ["nametag"]="名称标签", ["nametags"]="名称标签", ["dot"]="点", ["failing"]="失败", ["fails"]="失败", ["installed"]="已安装",
        ["upgrade"]="升级", ["upgrades"]="升级", ["level"]="等级", ["location"]="位置", ["position"]="位置", ["direction"]="方向"
    };
    private static readonly Dictionary<string, string> MinecraftColorNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["black"]="黑色", ["dark_blue"]="深蓝色", ["dark_green"]="深绿色", ["dark_aqua"]="深青色", ["dark_red"]="深红色",
        ["dark_purple"]="深紫色", ["gold"]="金色", ["gray"]="灰色", ["dark_gray"]="深灰色", ["blue"]="蓝色",
        ["green"]="绿色", ["aqua"]="青色", ["red"]="红色", ["light_purple"]="亮紫色", ["yellow"]="黄色", ["white"]="白色"
    };

    private Grid? modConfigsPage;
    private ListBox? modConfigModList;
    private TabControl? modConfigTabs;
    private ComboBox? modConfigProfileCombo;
    private ComboBox? modConfigLanguageCombo;
    private TextBox? modConfigSearch;
    private TextBlock? modConfigHint;
    private readonly List<ModConfigDraft> modConfigDrafts = [];
    private readonly Dictionary<ModConfigDraft, (string Search, string Language, List<TabItem> Tabs)> modConfigViewCache = [];
    private readonly Dictionary<string, List<string>> hotkeyDiscoveryCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<DiscoveredBooleanOption>> booleanDiscoveryCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ModInfo?> modTranslationInfoCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> modCategoryTranslationCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Label, string Tooltip)> modOptionTranslationCache = new(StringComparer.OrdinalIgnoreCase);
    private bool switchingModConfigProfile;
    private ModConfigApplySnapshot? activeModConfigSnapshot;

    private string ModConfigProfilesRoot => Path.Combine(SettingsStore.Root, "mod-config-profiles");

    private void BuildModConfigPage()
    {
        if (FindLogicalParent<Grid>(KeysPage) is not { } host || FindLogicalParent<StackPanel>(FindNavButton("3")) is not { } navigation) return;

        var nav = new RadioButton { Content = CreateMinecraftNavContent("4", "Mod 配置"), Tag = "4", Style = (Style)FindResource("Nav") };
        nav.Checked += Navigate; navigation.Children.Add(nav);

        modConfigsPage = new Grid { Visibility = Visibility.Collapsed };
        modConfigsPage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(285) });
        modConfigsPage.ColumnDefinitions.Add(new ColumnDefinition());
        modConfigsPage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(285) });

        var left = MakeModConfigCard();
        var leftStack = new Grid(); leftStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); leftStack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); leftStack.RowDefinitions.Add(new RowDefinition());
        var leftTitle = new TextBlock { Text = "检测到的独立配置", Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) }; Grid.SetRow(leftTitle, 0); leftStack.Children.Add(leftTitle);
        var leftHint = new TextBlock { Text = "只显示当前实例已安装且能够在此页修改参数的 Mod", Foreground = new SolidColorBrush(Color.FromRgb(166, 185, 203)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) }; Grid.SetRow(leftHint, 1); leftStack.Children.Add(leftHint);
        modConfigModList = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), DisplayMemberPath = "Definition.DisplayName" };
        modConfigModList.SelectionChanged += ModConfigModList_SelectionChanged;
        Grid.SetRow(modConfigModList, 2); leftStack.Children.Add(modConfigModList); left.Child = leftStack; Grid.SetColumn(left, 0); modConfigsPage.Children.Add(left);

        var center = MakeModConfigCard(new Thickness(10, 0, 10, 14));
        var centerGrid = new Grid(); centerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); centerGrid.RowDefinitions.Add(new RowDefinition());
        modConfigSearch = new TextBox { ToolTip = "搜索选项名称或当前值", Margin = new Thickness(0, 0, 0, 10) };
        modConfigSearch.TextChanged += (_, _) => RenderSelectedModConfigSafely(); Grid.SetRow(modConfigSearch, 0); centerGrid.Children.Add(modConfigSearch);
        modConfigTabs = new TabControl { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        modConfigTabs.PreviewMouseWheel += ModConfigTabs_PreviewMouseWheel;
        Grid.SetRow(modConfigTabs, 1); centerGrid.Children.Add(modConfigTabs);
        center.Child = centerGrid; Grid.SetColumn(center, 1); modConfigsPage.Children.Add(center);

        var right = MakeModConfigCard();
        modConfigProfileCombo = new ComboBox();
        modConfigProfileCombo.SelectionChanged += ModConfigProfile_SelectionChanged;
        modConfigScopeCombo = new ComboBox();
        modConfigScopeCombo.SelectionChanged += ModConfigScope_SelectionChanged;
        modConfigLanguageCombo = new ComboBox { ItemsSource = new[] { "中文优先", "中英双语", "English" }, SelectedItem = settings.ModConfigLanguage };
        modConfigLanguageCombo.SelectionChanged += (_, _) => { if (modConfigLanguageCombo.SelectedItem is string language) { settings.ModConfigLanguage = language; SettingsStore.Save(settings); RenderSelectedModConfigSafely(); } };
        modConfigHint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };

        var actions = new StackPanel();
        var fields = new WrapPanel();
        var fieldNames = new[] { "Mod 配置方案", "适用版本与加载器 [最低, 最高)", "选项显示语言" };
        var selectors = new[] { modConfigProfileCombo, modConfigScopeCombo, modConfigLanguageCombo };
        modConfigScopeCombo.ToolTip = "最低版本包含，最高版本不包含";
        for (var index = 0; index < selectors.Length; index++)
        {
            var field = new StackPanel { Margin = PreviewTheme.Enabled ? new Thickness(0, 0, index < 2 ? 10 : 0, 8) : new Thickness(0, 0, 0, 8) };
            var label = new TextBlock { Text = fieldNames[index], Margin = new Thickness(0, 0, 0, 5), TextWrapping = TextWrapping.Wrap };
            label.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            System.Windows.Automation.AutomationProperties.SetName(selectors[index], fieldNames[index]);
            field.Children.Add(label);
            field.Children.Add(selectors[index]);
            if (PreviewTheme.Enabled)
            {
                selectors[index].Width = index == 1 ? 205 : 150;
                fields.Children.Add(field);
            }
            else actions.Children.Add(field);
        }
        if (PreviewTheme.Enabled)
        {
            EnablePreviewItemRemoval<string>(modConfigProfileCombo, DeleteModConfigProfile);
            EnablePreviewItemRemoval<CompatibilityScope>(modConfigScopeCombo, DeleteModConfigScope, scope => scope.Id != "default");
            actions.Children.Add(fields);
            actions.Children.Add(PreviewToolbar(
                Action("保存 Mod 草稿", SaveModConfigProfile_Click),
                Action("应用全部 Mod", ApplyAllModConfigs_Click, primary: true),
                PreviewMore("Mod 配置操作",
                    ("新建配置", AddModConfigProfile_Click), ("重命名", RenameModConfigProfile_Click),
                    ("添加适用范围", AddModConfigScope_Click), ("检查迁移兼容性", PreviewModConfigMigration_Click),
                    ("仅应用当前 Mod", ApplySelectedModConfig_Click),
                    ("下次退出后自动应用 Mod 配置", (_, _) => QueueModApplication()),
                    ("取消当前实例的待应用配置", CancelPendingApplication_Click))));
        }
        else
        {
            foreach (var button in new[]
            {
                Action("新建配置", AddModConfigProfile_Click), Action("重命名", RenameModConfigProfile_Click),
                Action("删除当前配置", DeleteModConfigProfile_Click, destructive: true),
                Action("添加范围", AddModConfigScope_Click), Action("删除范围", DeleteModConfigScope_Click, destructive: true),
                Action("保存全部 Mod 草稿", SaveModConfigProfile_Click),
                Action("检查迁移兼容性", PreviewModConfigMigration_Click), Action("应用当前选中 Mod", ApplySelectedModConfig_Click),
                Action("应用全部已安装 Mod", ApplyAllModConfigs_Click, primary: true)
            }) actions.Children.Add(button);
        }
        modConfigHint.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        actions.Children.Add(modConfigHint);

        Button Action(string title, RoutedEventHandler handler, bool primary = false, bool destructive = false)
        {
            var button = MakeActionButton(title, handler, new Thickness(0, 0, PreviewTheme.Enabled ? 6 : 0, 6), primary);
            if (destructive) PreviewTheme.MarkDestructive(button);
            return button;
        }

        right.Child = new ScrollViewer
        {
            Content = actions,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly
        };
        Grid.SetColumn(right, 2); modConfigsPage.Children.Add(right);

        host.Children.Add(modConfigsPage); RefreshModConfigProfiles(); RefreshModConfigScopeSelector(true); RefreshModConfigPage();
    }

    private RadioButton? FindNavButton(string tag)
    {
        return FindDescendant<RadioButton>(this, x => Equals(x.Tag, tag));
    }

    private static T? FindDescendant<T>(DependencyObject root, Func<T, bool> predicate) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match && predicate(match)) return match;
            if (FindDescendant<T>(child, predicate) is { } nested) return nested;
        }
        return null;
    }

    private static Border MakeModConfigCard(Thickness? margin = null) => new()
    {
        Margin = margin ?? new Thickness(0, 0, 0, 14), Padding = new Thickness(18), CornerRadius = new CornerRadius(14),
        Background = new SolidColorBrush(Color.FromArgb(114, 0, 0, 0)), BorderBrush = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)), BorderThickness = new Thickness(1)
    };

    private Button MakeActionButton(string text, RoutedEventHandler handler, Thickness margin, bool primary = true)
    {
        var button = new Button { Content = text, Margin = margin };
        if (PreviewTheme.Enabled)
        {
            if (primary) button.SetResourceReference(StyleProperty, "PreviewPrimary");
        }
        else button.Background = new SolidColorBrush(primary ? Color.FromArgb(28, 0, 168, 255) : Color.FromArgb(18, 255, 255, 255));
        button.Click += handler; return button;
    }

    private void RefreshModConfigPage()
    {
        if (modConfigModList == null) return;
        var selectedModId = (modConfigModList.SelectedItem as ModConfigDraft)?.Definition.Id;
        modConfigDrafts.Clear();
        modConfigViewCache.Clear();
        modTranslationInfoCache.Clear(); modCategoryTranslationCache.Clear(); modOptionTranslationCache.Clear();
        if (!string.IsNullOrWhiteSpace(instance)) modConfigDrafts.AddRange(DiscoverModConfigDrafts(instance, mods));
        modConfigDrafts.Sort((left, right) => string.Compare(left.Definition.DisplayName, right.Definition.DisplayName, StringComparison.CurrentCultureIgnoreCase));
        modConfigModList.ItemsSource = null; modConfigModList.ItemsSource = modConfigDrafts;
        if (modConfigDrafts.Count > 0)
        {
            var selectedIndex = string.IsNullOrWhiteSpace(selectedModId) ? -1 : modConfigDrafts.FindIndex(draft => draft.Definition.Id.Equals(selectedModId, StringComparison.OrdinalIgnoreCase));
            modConfigModList.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
        }
        if (modConfigHint != null) modConfigHint.Text = modConfigDrafts.Count == 0 ? "请先导入包含这些 Mod 的游戏实例。" : $"已检测到 {modConfigDrafts.Count} 个可管理的独立 Mod 配置。";
        LoadModConfigProfileDraft();
    }

    private IEnumerable<ModConfigDraft> DiscoverModConfigDrafts(string targetInstance, Dictionary<string, ModInfo> installedMods, bool includeEditors = true)
    {
            var discovered = new List<ModConfigDraft>();
            var carpetDraft = DiscoverCarpetRuleConfig(targetInstance, installedMods);
            if (carpetDraft != null) discovered.Add(carpetDraft);
            foreach (var definition in SupportedModConfigs)
            {
                var path = Path.Combine(targetInstance, definition.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                var installed = installedMods.Keys.Any(id => definition.Aliases.Any(alias => id.Contains(alias, StringComparison.OrdinalIgnoreCase))) || File.Exists(path) || Directory.Exists(path);
                if (!installed) continue;
                var primary = Directory.Exists(path) ? Path.Combine(path, definition.PrimaryJson) : path;
                if (!File.Exists(primary)) continue;
                if (!TryReadEditableJsonObject(primary, out var json)) continue;
                var draft = new ModConfigDraft { Definition = definition, SourcePath = path, Json = json, IsDetected = true };
                draft.ConfigFiles.AddRange(Directory.Exists(path) ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Where(IsSupportedConfigFile) : [path]);
                if (includeEditors)
                {
                    draft.DiscoveredHotkeys.AddRange(DiscoverHotkeyNames(definition));
                    draft.DiscoveredOptions.AddRange(DiscoverBooleanOptions(definition, json));
                }
                discovered.Add(draft);
            }
            var coveredIds = discovered.SelectMany(draft => draft.Definition.Aliases.Append(draft.Definition.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return discovered.Concat(DiscoverAdditionalModConfigs(coveredIds, targetInstance, installedMods, includeEditors));
    }

    private IEnumerable<ModConfigDraft> DiscoverAdditionalModConfigs(HashSet<string> coveredIds, string targetInstance,
        Dictionary<string, ModInfo> installedMods, bool includeEditors)
    {
        var roots = EnumerateConfigRoots(targetInstance).ToList(); if (roots.Count == 0) yield break;
        var files = roots.SelectMany(root => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(IsSupportedConfigFile).Select(file => (Root: root, File: file))).ToList();
        var parsedConfigs = new Dictionary<string, (JsonObject? Json, bool Editable)>(StringComparer.OrdinalIgnoreCase);
        (JsonObject? Json, bool Editable) ReadConfig(string path)
        {
            if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)) return (null, false);
            if (parsedConfigs.TryGetValue(path, out var cached)) return cached;
            TryReadJsonObject(path, out var json);
            var result = (json, ContainsEditableConfigValue(json));
            parsedConfigs[path] = result;
            return result;
        }
        foreach (var mod in installedMods.Values.Where(mod => mod.Id != "minecraft" && !coveredIds.Any(id => ModIdMatches(id, mod.Id))))
        {
            var matches = files.Select(item => (item.Root, item.File, Score: ScoreConfigPath(item.Root, item.File, mod))).Where(item => item.Score > 0).OrderByDescending(item => item.Score).ThenBy(item => item.File.Length).ToList();
            if (matches.Count == 0) continue;
            var editable = matches.Where(item => ReadConfig(item.File).Editable).ToList();
            var primary = editable.Count > 0 ? editable[0].File : matches[0].File; var bestScore = editable.Count > 0 ? editable[0].Score : matches[0].Score;
            var selected = matches.Where(item => item.Score >= Math.Max(55, bestScore - 15)).Select(item => item.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (!selected.Contains(primary, StringComparer.OrdinalIgnoreCase)) selected.Insert(0, primary);
            var (json, _) = ReadConfig(primary);
            var commonDirectory = selected.Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1 && !roots.Contains(Path.GetDirectoryName(primary)!, StringComparer.OrdinalIgnoreCase) ? Path.GetDirectoryName(primary)! : primary;
            var relative = Path.GetRelativePath(targetInstance, commonDirectory).Replace('\\', '/');
            var primaryName = Directory.Exists(commonDirectory) ? Path.GetFileName(primary) : "";
            var definition = new ModConfigDefinition(mod.Id, mod.ChineseName, mod.EnglishName, relative, primaryName, [mod.Id]);
            var draft = new ModConfigDraft { Definition = definition, SourcePath = commonDirectory, Json = json == null ? null : (JsonObject)json.DeepClone(), IsDetected = true, IsAutoDiscovered = true, IsReadOnlyFormat = json == null };
            draft.ConfigFiles.AddRange(selected);
            if (includeEditors)
            {
                draft.DiscoveredHotkeys.AddRange(DiscoverHotkeyNames(definition));
                draft.DiscoveredOptions.AddRange(DiscoverBooleanOptions(definition, json));
            }
            yield return draft;
        }
    }

    private static IEnumerable<string> EnumerateConfigRoots(string instancePath)
    {
        foreach (var relative in new[] { "config", "defaultconfigs" })
        {
            var path = Path.Combine(instancePath, relative); if (Directory.Exists(path)) yield return path;
        }
        var saves = Path.Combine(instancePath, "saves");
        if (!Directory.Exists(saves)) yield break;
        foreach (var world in Directory.EnumerateDirectories(saves))
        {
            var path = Path.Combine(world, "serverconfig"); if (Directory.Exists(path)) yield return path;
        }
    }

    private static bool IsSupportedConfigFile(string path) => SupportedConfigExtensions.Contains(Path.GetExtension(path));
    private static bool ModIdMatches(string candidate, string modId) => NormalizeConfigToken(candidate).Equals(NormalizeConfigToken(modId), StringComparison.OrdinalIgnoreCase);
    private static string NormalizeConfigToken(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static int ScoreConfigPath(string configRoot, string file, ModInfo mod)
    {
        var relative = Path.GetRelativePath(configRoot, file); var firstPart = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        var id = NormalizeConfigToken(mod.Id); if (id.Length < 3) return NormalizeConfigToken(Path.GetFileNameWithoutExtension(file)).Equals(id, StringComparison.OrdinalIgnoreCase) ? 100 : 0;
        var directory = NormalizeConfigToken(firstPart); var name = NormalizeConfigToken(Path.GetFileNameWithoutExtension(file)); var english = NormalizeConfigToken(mod.EnglishName);
        if (directory.Equals(id, StringComparison.OrdinalIgnoreCase)) return 120;
        if (name.Equals(id, StringComparison.OrdinalIgnoreCase)) return 110;
        if (name.StartsWith(id, StringComparison.OrdinalIgnoreCase) || directory.StartsWith(id, StringComparison.OrdinalIgnoreCase)) return 90;
        if (name.Contains(id, StringComparison.OrdinalIgnoreCase) || directory.Contains(id, StringComparison.OrdinalIgnoreCase)) return 70;
        if (english.Length >= 5 && (name.Contains(english, StringComparison.OrdinalIgnoreCase) || directory.Contains(english, StringComparison.OrdinalIgnoreCase))) return 55;
        return 0;
    }

    private static bool TryReadJsonObject(string path, out JsonObject? json)
    {
        json = null;
        try
        {
            using var stream = File.OpenRead(path);
            json = JsonNode.Parse(stream, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject;
            return json != null;
        }
        catch (JsonException ex) { AppLog.Error($"已跳过无法解析的 Mod 配置：{path}", ex); }
        catch (IOException ex) { AppLog.Error($"无法读取 Mod 配置：{path}", ex); }
        catch (UnauthorizedAccessException ex) { AppLog.Error($"无法访问 Mod 配置：{path}", ex); }
        return false;
    }

    internal static bool TryReadEditableJsonObject(string path, out JsonObject? json)
    {
        if (!TryReadJsonObject(path, out json) || json == null) return false;
        return ContainsEditableConfigValue(json);
    }

    private static bool ContainsEditableConfigValue(JsonNode? node)
    {
        if (node is JsonValue) return true;
        if (node is JsonArray) return false;
        if (node is not JsonObject obj) return false;
        if (IsEditableConfigObject(obj)) return true;
        return obj.Any(item => ContainsEditableConfigValue(item.Value));
    }

    private void ModConfigModList_SelectionChanged(object sender, SelectionChangedEventArgs e) => RenderSelectedModConfigSafely();

    private void RenderSelectedModConfigSafely()
    {
        try { RenderSelectedModConfig(); }
        catch (Exception ex)
        {
            modConfigTabs?.Items.Clear();
            StatusText.Text = "此 Mod 的配置页面生成失败";
            AppDialog.Show($"无法生成此 Mod 的配置页面：\n{ex.Message}\n\n该错误不会影响其他 Mod。", "配置页面错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ModConfigTabs_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (modConfigTabs?.Template.FindName("HeaderScroll", modConfigTabs) is not ScrollViewer header || header.ScrollableWidth <= 0 || e.OriginalSource is not DependencyObject source || !IsVisualDescendantOf(source, header)) return;
        header.ScrollToHorizontalOffset(Math.Clamp(header.HorizontalOffset - e.Delta * .65, 0, header.ScrollableWidth));
        e.Handled = true;
    }

    private static bool IsVisualDescendantOf(DependencyObject child, DependencyObject ancestor)
    {
        for (DependencyObject? current = child; current != null; current = VisualTreeHelper.GetParent(current)) if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }

    private void RenderSelectedModConfig()
    {
        if (modConfigTabs == null) return; modConfigTabs.Items.Clear();
        if (modConfigModList?.SelectedItem is not ModConfigDraft draft) return;
        if (draft.CarpetRules != null) { RenderCarpetRuleConfig(draft); return; }
        if (draft.Json == null)
        {
            var panel = new StackPanel { Margin = new Thickness(4) };
            panel.Children.Add(new TextBlock { Text = "已检测到此 Mod 的独立配置。当前格式暂不进行结构化编辑，但会随配置方案一起保存和覆盖。", Foreground = new SolidColorBrush(Color.FromRgb(166, 185, 203)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 4, 12) });
            foreach (var file in draft.ConfigFiles)
            {
                var relative = Path.GetRelativePath(instance, file);
                panel.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8), Child = new TextBlock { Text = relative, ToolTip = file, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap } });
            }
            modConfigTabs.Items.Add(new TabItem { Header = "配置文件", Content = MakeModConfigScroll(panel) }); modConfigTabs.SelectedIndex = 0; return;
        }
        var search = modConfigSearch?.Text?.Trim() ?? "";
        if (modConfigViewCache.TryGetValue(draft, out var cached) && cached.Search == search && cached.Language == settings.ModConfigLanguage)
        {
            foreach (var tab in cached.Tabs) modConfigTabs.Items.Add(tab);
            if (modConfigTabs.Items.Count > 0) modConfigTabs.SelectedIndex = 0;
            return;
        }
        var categoryPanels = new Dictionary<string, StackPanel>(StringComparer.OrdinalIgnoreCase);
        var generalPanel = new StackPanel { Margin = new Thickness(4) };
        foreach (var category in draft.Json)
        {
            if (category.Key == "TweakHotkeys" && draft.Json["TweakToggles"] is JsonObject) continue;
            if (category.Key == "DisableHotkeys" && draft.Json["DisableToggles"] is JsonObject) continue;
            if (category.Value is JsonObject group)
            {
                var panel = new StackPanel { Margin = new Thickness(4) };
                RenderJsonObjectRows(draft, category.Key, group, panel, search, "");
                if (panel.Children.Count == 0) continue;
                if (CountEditableConfigValues(group) > 1) categoryPanels[category.Key] = panel;
                else
                {
                    generalPanel.Children.Add(new TextBlock { Text = TranslateCategory(draft, category.Key), Foreground = new SolidColorBrush(Color.FromRgb(103, 190, 245)), FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 8, 4, 7) });
                    foreach (UIElement child in panel.Children.Cast<UIElement>().ToList()) { panel.Children.Remove(child); generalPanel.Children.Add(child); }
                }
            }
            else if (category.Value is JsonValue && (search.Length == 0 || (category.Key + category.Value).Contains(search, StringComparison.OrdinalIgnoreCase)))
                generalPanel.Children.Add(BuildModOptionRow(draft, "General", draft.Json, category.Key, category.Value));
        }
        if (generalPanel.Children.Count > 0)
        {
            if (categoryPanels.TryGetValue("General", out var existingGeneral))
            {
                foreach (UIElement child in existingGeneral.Children.Cast<UIElement>().ToList()) { existingGeneral.Children.Remove(child); generalPanel.Children.Add(child); }
                categoryPanels.Remove("General");
            }
            var mergedPanels = new Dictionary<string, StackPanel>(StringComparer.OrdinalIgnoreCase) { ["General"] = generalPanel };
            foreach (var item in categoryPanels) mergedPanels[item.Key] = item.Value;
            categoryPanels = mergedPanels;
        }
        var existingHotkeys = CollectExistingHotkeyNames(draft.Json);
        var discovered = draft.DiscoveredHotkeys.Where(key => !existingHotkeys.Contains(key)).Where(key => search.Length == 0 || TranslateConfigOption(draft, "Hotkeys", key).Label.Contains(search, StringComparison.OrdinalIgnoreCase) || key.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        if (discovered.Count > 0)
        {
            var category = DiscoveredHotkeyCategory(draft.Json, draft.Definition.Id);
            if (!categoryPanels.TryGetValue(category, out var panel)) categoryPanels[category] = panel = new StackPanel { Margin = new Thickness(4) };
            foreach (var key in discovered) panel.Children.Add(BuildDiscoveredHotkeyRow(draft, key));
        }
        var existingOptions = CollectExistingConfigNames(draft.Json);
        var discoveredOptions = draft.DiscoveredOptions
            .Where(option => !existingOptions.Contains(option.Key))
            .Where(option => search.Length == 0 || TranslateConfigOption(draft, option.Category, option.Key).Label.Contains(search, StringComparison.OrdinalIgnoreCase) || option.Key.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (discoveredOptions.Count > 0)
        {
            foreach (var option in discoveredOptions)
            {
                if (!categoryPanels.TryGetValue(option.Category, out var panel)) categoryPanels[option.Category] = panel = new StackPanel { Margin = new Thickness(4) };
                panel.Children.Add(BuildDiscoveredBooleanRow(draft, option));
            }
        }
        var tabs = categoryPanels.Select(category => new TabItem { Header = TranslateCategory(draft, category.Key), Content = MakeModConfigScroll(category.Value) }).ToList();
        modConfigViewCache[draft] = (search, settings.ModConfigLanguage, tabs);
        foreach (var tab in tabs) modConfigTabs.Items.Add(tab);
        if (modConfigTabs.Items.Count > 0) modConfigTabs.SelectedIndex = 0;
    }

    private static ScrollViewer MakeModConfigScroll(Panel panel) => new() { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 10, 2, 0) };

    private void RenderJsonObjectRows(ModConfigDraft draft, string category, JsonObject group, Panel panel, string search, string path)
    {
        foreach (var option in group)
        {
            var fullPath = string.IsNullOrWhiteSpace(path) ? option.Key : $"{path}.{option.Key}";
            if (option.Value == null) continue;
            var valueText = option.Value?.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) ?? "null";
            if (option.Value is JsonObject nested && !IsEditableConfigObject(nested))
            {
                var nestedPanel = new StackPanel { Margin = new Thickness(10, 3, 0, 5) };
                RenderJsonObjectRows(draft, category, nested, nestedPanel, search, fullPath);
                if (nestedPanel.Children.Count == 0) continue;
                panel.Children.Add(new TextBlock { Text = TranslateConfigOption(draft, category, option.Key).Label, ToolTip = fullPath, Foreground = new SolidColorBrush(Color.FromRgb(103, 190, 245)), FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 8, 4, 7) });
                panel.Children.Add(nestedPanel); continue;
            }
            if (search.Length > 0 && !(fullPath + valueText + TranslateConfigOption(draft, category, option.Key).Label).Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
            JsonObject? pairedHotkey = null;
            if (category == "TweakToggles" && draft.Json?["TweakHotkeys"] is JsonObject tweakHotkeys) pairedHotkey = tweakHotkeys[option.Key] as JsonObject;
            if (category == "DisableToggles" && draft.Json?["DisableHotkeys"] is JsonObject disableHotkeys) pairedHotkey = disableHotkeys[option.Key] as JsonObject;
            panel.Children.Add(BuildModOptionRow(draft, category, group, option.Key, option.Value, pairedHotkey));
        }
    }

    private static bool IsEditableConfigObject(JsonObject value)
    {
        if (value.ContainsKey("enabled") || value.ContainsKey("hotkey") || value.ContainsKey("keys") || value.ContainsKey("keybind") || value.ContainsKey("shortcut")) return true;
        return value.Count == 1 && value.First().Key == "value";
    }

    private static int CountEditableConfigValues(JsonNode? node)
    {
        if (node is JsonValue) return 1;
        if (node is JsonArray) return 1;
        if (node is null) return 0;
        if (node is not JsonObject obj) return 0;
        if (IsEditableConfigObject(obj)) return 1;
        return obj.Sum(item => CountEditableConfigValues(item.Value));
    }

    private static HashSet<string> CollectExistingHotkeyNames(JsonObject root)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(JsonObject current)
        {
            foreach (var item in current)
            {
                if (item.Value is not JsonObject child) continue;
                if (child.ContainsKey("keys") || child.ContainsKey("hotkey") || child.ContainsKey("keybind") || child.ContainsKey("shortcut")) result.Add(item.Key);
                Walk(child);
            }
        }
        Walk(root); return result;
    }

    private static HashSet<string> CollectExistingConfigNames(JsonObject root)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(JsonObject current)
        {
            foreach (var item in current)
            {
                result.Add(item.Key);
                if (item.Value is JsonObject child) Walk(child);
            }
        }
        Walk(root); return result;
    }

    private FrameworkElement BuildModOptionRow(ModConfigDraft draft, string category, JsonObject owner, string key, JsonNode? value, JsonObject? pairedHotkey = null)
    {
        var editOwner = owner; var editKey = key; var editableValue = value;
        if (value is JsonObject wrapper && wrapper.Count == 1)
        {
            var wrapped = wrapper.First();
            if (wrapped.Key is "keys" or "value") { editOwner = wrapper; editKey = wrapped.Key; editableValue = wrapped.Value; }
        }
        var border = new Border { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(12, 9, 12, 9), CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), BorderBrush = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)), BorderThickness = new Thickness(1) };
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        var translated = TranslateConfigOption(draft, category, key);
        var label = new TextBlock { Text = translated.Label, ToolTip = translated.Tooltip, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) }; grid.Children.Add(label);
        FrameworkElement editor;
        var hasDetectedHotkey = TryResolveHotkey(value, out var detectedHotkeyOwner, out var detectedHotkeyKey);
        if (value is JsonObject compound && compound["enabled"] is JsonValue enabledValue && enabledValue.TryGetValue<bool>(out var compoundEnabled) && hasDetectedHotkey)
        {
            editor = BuildToggleHotkeyEditor(compound, "enabled", compoundEnabled, detectedHotkeyOwner!, detectedHotkeyKey!);
        }
        else if (pairedHotkey != null && editableValue is JsonValue pairedScalar && pairedScalar.TryGetValue<bool>(out var pairedEnabled))
        {
            TryResolveHotkey(pairedHotkey, out var pairedOwner, out var pairedKey);
            editor = BuildToggleHotkeyEditor(editOwner, editKey, pairedEnabled, pairedOwner ?? pairedHotkey, pairedKey ?? "keys");
        }
        else if (hasDetectedHotkey)
        {
            editor = BuildHotkeyEditor(detectedHotkeyOwner!, detectedHotkeyKey!);
        }
        else if (editKey == "keys")
        {
            editor = BuildHotkeyEditor(editOwner, editKey);
        }
        else if (editableValue is JsonValue scalar && scalar.TryGetValue<bool>(out var boolean))
        {
            var toggle = new CheckBox { Content = boolean ? "true" : "false", IsChecked = boolean, Foreground = new SolidColorBrush(boolean ? Color.FromRgb(88, 220, 120) : Color.FromRgb(255, 105, 115)), HorizontalAlignment = HorizontalAlignment.Stretch };
            toggle.Checked += (_, _) => { editOwner[editKey] = true; toggle.Content = "true"; toggle.Foreground = new SolidColorBrush(Color.FromRgb(88, 220, 120)); MarkModConfigDraftChanged(); };
            toggle.Unchecked += (_, _) => { editOwner[editKey] = false; toggle.Content = "false"; toggle.Foreground = new SolidColorBrush(Color.FromRgb(255, 105, 115)); MarkModConfigDraftChanged(); }; editor = toggle;
        }
        else if (editableValue is JsonValue textValue && textValue.TryGetValue<string>(out var stringValue) && MinecraftColorNames.ContainsKey(stringValue))
        {
            var choices = MinecraftColorNames.Select(item => new LocalizedConfigChoice(item.Key, item.Value)).ToList();
            var combo = new ComboBox { ItemsSource = choices, SelectedItem = choices.First(item => item.Value.Equals(stringValue, StringComparison.OrdinalIgnoreCase)) };
            combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is LocalizedConfigChoice choice) { editOwner[editKey] = choice.Value; MarkModConfigDraftChanged(); } };
            editor = combo;
        }
        else
        {
            var text = new TextBox { Text = ScalarDisplay(editableValue), ToolTip = editKey == "keys" ? "填写 MaLiLib 快捷键，例如 X,C；空白表示未绑定。" : "复杂值可直接填写 JSON。" };
            text.LostFocus += (_, _) => { editOwner[editKey] = ParseEditedValue(text.Text, editableValue); MarkModConfigDraftChanged(); }; editor = text;
        }
        Grid.SetColumn(editor, 1); grid.Children.Add(editor); border.Child = grid; return border;
    }

    private static bool TryResolveHotkey(JsonNode? value, out JsonObject? owner, out string? key)
    {
        owner = null; key = null; if (value is not JsonObject obj) return false;
        foreach (var candidate in new[] { "keys", "keybind", "shortcut", "binding" })
        {
            if (obj[candidate] is JsonValue scalar && scalar.TryGetValue<string>(out _)) { owner = obj; key = candidate; return true; }
        }
        foreach (var container in new[] { "hotkey", "keybind", "shortcut", "binding" })
        {
            if (obj[container] is not JsonObject nested) continue;
            foreach (var candidate in new[] { "keys", "key", "value", "binding" })
                if (nested[candidate] is JsonValue scalar && scalar.TryGetValue<string>(out _)) { owner = nested; key = candidate; return true; }
        }
        return false;
    }

    private FrameworkElement BuildToggleHotkeyEditor(JsonObject toggleOwner, string toggleKey, bool enabled, JsonObject hotkeyOwner, string hotkeyKey)
    {
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) }); grid.ColumnDefinitions.Add(new ColumnDefinition());
        var toggle = new Button { Content = enabled ? "true" : "false", Foreground = new SolidColorBrush(enabled ? Color.FromRgb(88, 220, 120) : Color.FromRgb(255, 105, 115)), Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)), Margin = new Thickness(0, 0, 8, 0) };
        toggle.Click += (_, _) => { var next = !(toggleOwner[toggleKey]?.GetValue<bool>() ?? false); toggleOwner[toggleKey] = next; toggle.Content = next ? "true" : "false"; toggle.Foreground = new SolidColorBrush(next ? Color.FromRgb(88, 220, 120) : Color.FromRgb(255, 105, 115)); MarkModConfigDraftChanged(); };
        grid.Children.Add(toggle);
        var hotkey = BuildHotkeyEditor(hotkeyOwner, hotkeyKey); Grid.SetColumn(hotkey, 1); grid.Children.Add(hotkey); return grid;
    }

    private FrameworkElement BuildHotkeyEditor(JsonObject owner, string key)
    {
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 112 }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
        var initialBinding = owner[key]?.GetValue<string>();
        var button = new Button { Content = HotkeyDisplay(initialBinding), ToolTip = HotkeyDisplay(initialBinding), MinWidth = 112, Padding = new Thickness(8, 6, 8, 6), Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)), Foreground = Brushes.White, HorizontalContentAlignment = HorizontalAlignment.Center };
        var capturing = false;
        Key? pendingModifier = null;
        void FinishHotkey(string binding)
        {
            owner[key] = binding; button.Content = HotkeyDisplay(binding); button.ToolTip = button.Content;
            if (ReferenceEquals(mouseBindingCapture?.Owner, button)) mouseBindingCapture = null;
            capturing = false; pendingModifier = null; MarkModConfigDraftChanged();
        }
        void CancelHotkey()
        {
            if (ReferenceEquals(mouseBindingCapture?.Owner, button)) mouseBindingCapture = null;
            capturing = false;
            pendingModifier = null;
            button.Content = HotkeyDisplay(owner[key]?.GetValue<string>());
            button.ToolTip = button.Content;
        }
        void BindWithModifiers(string? code)
        {
            pendingModifier = null;
            var main = MinecraftKeyCodes.ToMaliBinding(code);
            if (main == null) { button.Content = "不支持此按键，请重新按键…"; return; }
            var modifiers = new[] { Key.LeftCtrl, Key.RightCtrl, Key.LeftShift, Key.RightShift, Key.LeftAlt, Key.RightAlt };
            var parts = modifiers.Where(Keyboard.IsKeyDown).Select(modifier => MinecraftKeyCodes.ToMali(modifier));
            FinishHotkey(string.Join(',', parts.Append(main)));
        }
        TrackBindingMouseInput(button, CancelHotkey);
        button.Click += (_, _) =>
        {
            capturing = true;
            pendingModifier = null;
            mouseBindingCapture = (button, BindWithModifiers);
            button.Content = "按下组合键或鼠标键…";
            button.Focus();
            Keyboard.Focus(button);
        };
        button.PreviewKeyDown += (_, e) =>
        {
            if (!capturing) return; e.Handled = true; var pressed = e.Key == Key.System ? e.SystemKey : e.Key;
            if (MinecraftKeyCodes.IsModifier(pressed)) { pendingModifier = pressed; button.Content = "继续按主键，或松开绑定修饰键…"; return; }
            if (pressed == Key.Escape) { CancelHotkey(); return; }
            BindWithModifiers(CapturedMinecraftKey(pressed));
        };
        button.PreviewKeyUp += (_, e) =>
        {
            var pressed = e.Key == Key.System ? e.SystemKey : e.Key;
            if (capturing && pressed == Key.PrintScreen)
            {
                e.Handled = true;
                BindWithModifiers(CapturedMinecraftKey(pressed));
                return;
            }
            if (!capturing || pendingModifier != pressed) return;
            e.Handled = true;
            if (MinecraftKeyCodes.ToMaliBinding(CapturedMinecraftKey(pressed)) is { } binding) FinishHotkey(binding);
        };
        grid.Children.Add(button);
        var clear = new Button { Content = "×", ToolTip = "清除热键", Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0), Background = new SolidColorBrush(Color.FromRgb(58, 58, 58)) };
        clear.Click += (_, _) => FinishHotkey(""); Grid.SetColumn(clear, 1); grid.Children.Add(clear); return grid;
    }

    private static string HotkeyDisplay(string? value) => string.IsNullOrWhiteSpace(value) ? "NONE" : value.Replace("LEFT_CONTROL", "Ctrl").Replace("RIGHT_CONTROL", "RCtrl").Replace("LEFT_SHIFT", "Shift").Replace("RIGHT_SHIFT", "RShift").Replace("LEFT_ALT", "Alt").Replace("RIGHT_ALT", "RAlt").Replace("KP_", "Num ").Replace(',', '+');


    private FrameworkElement BuildDiscoveredHotkeyRow(ModConfigDraft draft, string key)
    {
        var border = new Border { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(12, 9, 12, 9), CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), BorderBrush = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)), BorderThickness = new Thickness(1) };
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        var translated = TranslateConfigOption(draft, "Hotkeys", key); grid.Children.Add(new TextBlock { Text = translated.Label, ToolTip = translated.Tooltip, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) });
        var editor = BuildHotkeyEditor(draft.HotkeyOverrides, key); Grid.SetColumn(editor, 1); grid.Children.Add(editor); border.Child = grid; return border;
    }

    private FrameworkElement BuildDiscoveredBooleanRow(ModConfigDraft draft, DiscoveredBooleanOption option)
    {
        var border = new Border { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(12, 9, 12, 9), CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), BorderBrush = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)), BorderThickness = new Thickness(1) };
        var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        var translated = TranslateConfigOption(draft, option.Category, option.Key);
        grid.Children.Add(new TextBlock { Text = translated.Label, ToolTip = translated.Tooltip, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) });
        var combo = new ComboBox { ItemsSource = new[] { "使用 Mod 默认", "强制启用", "强制禁用" }, SelectedIndex = draft.BooleanOverrides.TryGetValue(option.Key, out var enabled) ? enabled ? 1 : 2 : 0 };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex == 0) draft.BooleanOverrides.Remove(option.Key);
            else draft.BooleanOverrides[option.Key] = combo.SelectedIndex == 1;
            MarkModConfigDraftChanged();
        };
        Grid.SetColumn(combo, 1); grid.Children.Add(combo); border.Child = grid; return border;
    }

    private List<string> DiscoverHotkeyNames(ModConfigDefinition definition)
    {
        var info = FindModTranslationInfo(definition); if (info == null || string.IsNullOrWhiteSpace(info.JarPath) || !File.Exists(info.JarPath)) return [];
        var cacheKey = $"{info.JarPath}|{File.GetLastWriteTimeUtc(info.JarPath).Ticks}";
        if (hotkeyDiscoveryCache.TryGetValue(cacheKey, out var cached)) return cached;
        var prefixes = definition.Id == "inventoryprofilesnext" ? new[] { "inventoryprofiles.config.name." } : new[] { $"{definition.Id}.config.name.", $"{definition.Id}.config.hotkey.name." };
        var candidates = info.EnglishTranslations.Keys.Concat(info.ChineseTranslations.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(key => prefixes.FirstOrDefault(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) is { } prefix ? key[prefix.Length..] : null)
            .Where(key => !string.IsNullOrWhiteSpace(key)).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        try
        {
            using var zip = ZipFile.OpenRead(info.JarPath); var hotkeyClassText = new StringBuilder();
            foreach (var entry in zip.Entries.Where(entry => entry.FullName.EndsWith(".class", StringComparison.OrdinalIgnoreCase) && (entry.FullName.Contains("hotkey", StringComparison.OrdinalIgnoreCase) || entry.FullName.Contains("keybind", StringComparison.OrdinalIgnoreCase) || entry.FullName.Contains("shortcut", StringComparison.OrdinalIgnoreCase))))
            {
                using var stream = entry.Open(); using var memory = new MemoryStream(); stream.CopyTo(memory); hotkeyClassText.Append(Encoding.Latin1.GetString(memory.ToArray()));
            }
            var classText = hotkeyClassText.ToString();
            var result = candidates.Where(key => classText.Contains(key, StringComparison.OrdinalIgnoreCase) || classText.Contains(key.ToUpperInvariant(), StringComparison.Ordinal)).Order(StringComparer.OrdinalIgnoreCase).ToList();
            hotkeyDiscoveryCache[cacheKey] = result; return result;
        }
        catch { return []; }
    }

    private List<DiscoveredBooleanOption> DiscoverBooleanOptions(ModConfigDefinition definition, JsonObject? json)
    {
        var info = FindModTranslationInfo(definition); if (info == null || string.IsNullOrWhiteSpace(info.JarPath) || !File.Exists(info.JarPath)) return [];
        var categorySignature = json == null ? "" : string.Join(',', CollectExistingConfigNames(json).Order(StringComparer.OrdinalIgnoreCase));
        var cacheKey = $"{info.JarPath}|{File.GetLastWriteTimeUtc(info.JarPath).Ticks}|{categorySignature}";
        if (booleanDiscoveryCache.TryGetValue(cacheKey, out var cached)) return cached;
        var existing = json == null ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : CollectExistingConfigNames(json);
        var hotkeys = DiscoverHotkeyNames(definition).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var translationKey in info.EnglishTranslations.Keys.Concat(info.ChineseTranslations.Keys))
        {
            var markers = new[] { ".config.name.", ".config.prettyName.", ".config.feature_toggle.prettyName.", ".config.disable_toggle.prettyName." };
            foreach (var marker in markers)
            {
                var index = translationKey.IndexOf(marker, StringComparison.OrdinalIgnoreCase); if (index < 0) continue;
                var candidate = translationKey[(index + marker.Length)..];
                var englishLabel = info.EnglishTranslations.TryGetValue(translationKey, out var translated) ? translated : "";
                if (!string.IsNullOrWhiteSpace(candidate) && !candidate.Contains('.') && !existing.Contains(candidate) && !hotkeys.Contains(candidate) && IsLikelyBooleanConfig(candidate, englishLabel)) candidates.Add(candidate);
            }
        }
        if (candidates.Count == 0) return [];
        try
        {
            using var zip = ZipFile.OpenRead(info.JarPath);
            var result = new Dictionary<string, DiscoveredBooleanOption>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries.Where(entry => entry.FullName.EndsWith(".class", StringComparison.OrdinalIgnoreCase)
                && (entry.FullName.Contains("config", StringComparison.OrdinalIgnoreCase) || entry.FullName.Contains("feature", StringComparison.OrdinalIgnoreCase) || entry.FullName.Contains("setting", StringComparison.OrdinalIgnoreCase) || entry.FullName.Contains("toggle", StringComparison.OrdinalIgnoreCase) || entry.FullName.Contains("option", StringComparison.OrdinalIgnoreCase))
                && !entry.FullName.Contains("hotkey", StringComparison.OrdinalIgnoreCase) && !entry.FullName.Contains("keybind", StringComparison.OrdinalIgnoreCase) && !entry.FullName.Contains("shortcut", StringComparison.OrdinalIgnoreCase)))
            {
                using var stream = entry.Open(); using var memory = new MemoryStream(); stream.CopyTo(memory); var classText = Encoding.Latin1.GetString(memory.ToArray());
                var className = Path.GetFileNameWithoutExtension(entry.FullName).Split('$')[0];
                var category = GuessDiscoveredCategory(json, entry.FullName, className);
                foreach (var candidate in candidates)
                    if (!result.ContainsKey(candidate) && (classText.Contains(candidate, StringComparison.OrdinalIgnoreCase) || classText.Contains(ToSnakeCase(candidate), StringComparison.OrdinalIgnoreCase)))
                        result[candidate] = new DiscoveredBooleanOption(category, candidate);
            }
            var discovered = result.Values.OrderBy(option => option.Category, StringComparer.OrdinalIgnoreCase).ThenBy(option => option.Key, StringComparer.OrdinalIgnoreCase).ToList();
            booleanDiscoveryCache[cacheKey] = discovered; return discovered;
        }
        catch { return []; }
    }

    private static bool IsLikelyBooleanConfig(string key, string englishLabel)
    {
        var normalized = ToSnakeCase(key);
        if (normalized.StartsWith("enable_") || normalized.StartsWith("disable_") || normalized.StartsWith("show_") || normalized.StartsWith("allow_") || normalized.StartsWith("always_") || normalized.StartsWith("use_") || normalized.StartsWith("prevent_") || normalized.StartsWith("remember_") || normalized.StartsWith("auto_") || normalized.StartsWith("highlight_") || normalized.StartsWith("continuous_")) return true;
        var label = CleanMinecraftFormatting(englishLabel);
        return label.StartsWith("Enable ", StringComparison.OrdinalIgnoreCase) || label.StartsWith("Disable ", StringComparison.OrdinalIgnoreCase) || label.StartsWith("Show ", StringComparison.OrdinalIgnoreCase) || label.StartsWith("Allow ", StringComparison.OrdinalIgnoreCase) || label.StartsWith("Always ", StringComparison.OrdinalIgnoreCase) || label.StartsWith("Use ", StringComparison.OrdinalIgnoreCase) || label.StartsWith("Prevent ", StringComparison.OrdinalIgnoreCase);
    }

    private static string GuessDiscoveredCategory(JsonObject? json, string classPath, string className)
    {
        if (json != null)
            foreach (var category in json.Select(item => item.Key))
                if (classPath.Contains(category, StringComparison.OrdinalIgnoreCase) || className.Contains(category, StringComparison.OrdinalIgnoreCase)) return category;
        if (className.Contains("feature", StringComparison.OrdinalIgnoreCase) || className.Contains("toggle", StringComparison.OrdinalIgnoreCase)) return "Features";
        if (className.Contains("gui", StringComparison.OrdinalIgnoreCase)) return "GuiSettings";
        return className.EndsWith("Config", StringComparison.OrdinalIgnoreCase) ? "ModSettings" : className;
    }

    private static string ScalarDisplay(JsonNode? value)
    {
        if (value is JsonValue scalar && scalar.TryGetValue<string>(out var text)) return text;
        return value?.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) ?? "null";
    }

    private static JsonNode? ParseEditedValue(string text, JsonNode? original)
    {
        try
        {
            if (original is JsonValue value)
            {
                if (value.TryGetValue<int>(out _) && int.TryParse(text, out var integer)) return JsonValue.Create(integer);
                if (value.TryGetValue<double>(out _) && double.TryParse(text, out var number)) return JsonValue.Create(number);
                if (value.TryGetValue<string>(out _)) return JsonValue.Create(text);
            }
            return JsonNode.Parse(text);
        }
        catch { return JsonValue.Create(text); }
    }

    private string TranslateCategory(ModConfigDraft draft, string category)
    {
        var cacheKey = $"{draft.Definition.Id}|{settings.ModConfigLanguage}|{category}";
        if (modCategoryTranslationCache.TryGetValue(cacheKey, out var cached)) return cached;
        var fallback = HumanizeConfigName(category);
        var info = FindModTranslationInfo(draft.Definition);
        var tokens = new[] { category, ToSnakeCase(category) };
        var chinese = info == null ? null : FindTranslation(info.ChineseTranslations, tokens, true, true);
        var english = info == null ? null : FindTranslation(info.EnglishTranslations, tokens, true, true);
        return modCategoryTranslationCache[cacheKey] = FormatLocalizedLabel(chinese ?? TranslateGenericConfigName(category), english ?? fallback, fallback);
    }

    private (string Label, string Tooltip) TranslateConfigOption(ModConfigDraft draft, string category, string key)
    {
        var cacheKey = $"{draft.Definition.Id}|{settings.ModConfigLanguage}|{category}|{key}";
        if (modOptionTranslationCache.TryGetValue(cacheKey, out var cached)) return cached;
        var fallback = HumanizeConfigName(key); var info = FindModTranslationInfo(draft.Definition);
        var candidates = BuildTranslationCandidates(draft.Definition.Id, category, key);
        var chinese = info == null ? null : FindFirst(info.ChineseTranslations, candidates) ?? FindTranslation(info.ChineseTranslations, [key, ToSnakeCase(key)], false, false);
        var english = info == null ? null : FindFirst(info.EnglishTranslations, candidates) ?? FindTranslation(info.EnglishTranslations, [key, ToSnakeCase(key)], false, false);
        var commentCandidates = candidates.Select(x => x.Replace(".name.", ".comment.").Replace(".prettyName.", ".comment.").Replace("config.name.", "config.description.")).ToArray();
        var chineseComment = info == null ? null : FindFirst(info.ChineseTranslations, commentCandidates) ?? FindTranslation(info.ChineseTranslations, [key, ToSnakeCase(key)], false, true);
        var englishComment = info == null ? null : FindFirst(info.EnglishTranslations, commentCandidates) ?? FindTranslation(info.EnglishTranslations, [key, ToSnakeCase(key)], false, true);
        var label = FormatLocalizedLabel(chinese ?? TranslateGenericConfigName(key), english ?? fallback, fallback);
        var description = FormatLocalizedDescription(chineseComment, englishComment);
        return modOptionTranslationCache[cacheKey] = (label, string.IsNullOrWhiteSpace(description) ? key : $"{description}\n\n配置键：{key}");
    }

    private ModInfo? FindModTranslationInfo(ModConfigDefinition definition)
    {
        if (modTranslationInfoCache.TryGetValue(definition.Id, out var cached)) return cached;
        foreach (var alias in definition.Aliases)
            if (mods.TryGetValue(alias, out var exact)) return modTranslationInfoCache[definition.Id] = exact;
        var result = mods.Values.FirstOrDefault(info => definition.Aliases.Any(alias => info.Id.Contains(alias, StringComparison.OrdinalIgnoreCase)) ||
            info.ChineseTranslations.Keys.Concat(info.EnglishTranslations.Keys).Any(k => k.StartsWith(definition.Id + ".", StringComparison.OrdinalIgnoreCase) || (definition.Id == "inventoryprofilesnext" && k.StartsWith("inventoryprofiles.", StringComparison.OrdinalIgnoreCase))));
        modTranslationInfoCache[definition.Id] = result; return result;
    }

    private static string[] BuildTranslationCandidates(string modId, string category, string key)
    {
        var snake = ToSnakeCase(key); var lowerCategory = ToSnakeCase(category);
        if (modId == "inventoryprofilesnext") return [$"inventoryprofiles.config.name.{key}", $"inventoryprofiles.config.name.{snake}"];
        var prefix = modId switch { "tweakeroo" => "tweakeroo", "litematica" => "litematica", "minihud" => "minihud", "itemscroller" => "itemscroller", _ => modId };
        var section = category switch
        {
            "TweakToggles" or "TweakHotkeys" => "feature_toggle",
            "DisableToggles" or "DisableHotkeys" => "disable_toggle",
            "GenericHotkeys" or "Hotkeys" => "hotkey",
            "Fixes" => "fix",
            "Lists" => "list",
            _ => lowerCategory.Replace("_hotkeys", "").Replace("_settings", "")
        };
        return [$"{prefix}.config.{section}.prettyName.{key}", $"{prefix}.config.{section}.name.{key}", $"{prefix}.config.{section}.name.{snake}", $"{prefix}.config.name.{key}", $"{prefix}.config.name.{snake}"];
    }

    private static string? FindFirst(Dictionary<string, string> translations, IEnumerable<string> candidates)
    {
        foreach (var candidate in candidates) if (translations.TryGetValue(candidate, out var value) && !string.IsNullOrWhiteSpace(value)) return CleanMinecraftFormatting(value);
        return null;
    }

    private static string? FindTranslation(Dictionary<string, string> translations, IEnumerable<string> tokens, bool category, bool comment)
    {
        foreach (var token in tokens)
        {
            var normalized = NormalizeConfigToken(token);
            var matches = translations.Where(pair => pair.Key.EndsWith("." + token, StringComparison.OrdinalIgnoreCase) ||
                NormalizeConfigToken(pair.Key.Split('.').Last()).Equals(normalized, StringComparison.OrdinalIgnoreCase));
            if (comment)
            {
                matches = matches.Where(pair => pair.Key.Contains("comment", StringComparison.OrdinalIgnoreCase) || pair.Key.Contains("description", StringComparison.OrdinalIgnoreCase) || pair.Key.Contains("tooltip", StringComparison.OrdinalIgnoreCase));
            }
            else if (category)
            {
                matches = matches.Where(pair => pair.Key.Contains("category", StringComparison.OrdinalIgnoreCase) || pair.Key.Contains("config", StringComparison.OrdinalIgnoreCase) || pair.Key.Contains("screen", StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                var preferred = matches.Where(pair => pair.Key.Contains("name", StringComparison.OrdinalIgnoreCase) || pair.Key.Contains("config", StringComparison.OrdinalIgnoreCase) || pair.Key.Contains("option", StringComparison.OrdinalIgnoreCase) || pair.Key.Contains("setting", StringComparison.OrdinalIgnoreCase));
                if (preferred.Any()) matches = preferred;
            }
            var match = matches.FirstOrDefault(); if (!string.IsNullOrWhiteSpace(match.Value)) return CleanMinecraftFormatting(match.Value);
        }
        return null;
    }

    private static string? TranslateGenericConfigName(string value)
    {
        var words = Regex.Matches(value.Replace('_', ' ').Replace('-', ' ').Replace('.', ' '), @"[A-Z]+(?=[A-Z][a-z]|\b)|[A-Z]?[a-z]+|\d+")
            .Select(match => match.Value).ToList();
        if (words.Count == 0) return null;
        var translated = new List<string>(words.Count); var translatedCount = 0;
        foreach (var word in words)
        {
            if (word.All(char.IsDigit)) { translated.Add(word); continue; }
            if (GenericConfigTerms.TryGetValue(word, out var term)) { translated.Add(term); translatedCount++; }
            else translated.Add(word.All(char.IsUpper) ? word : word);
        }
        return translatedCount == 0 ? null : string.Concat(translated);
    }

    private string FormatLocalizedLabel(string? chinese, string? english, string fallback)
    {
        return settings.ModConfigLanguage switch
        {
            "English" => english ?? chinese ?? fallback,
            "中英双语" when !string.IsNullOrWhiteSpace(chinese) && !string.IsNullOrWhiteSpace(english) && !chinese.Equals(english, StringComparison.OrdinalIgnoreCase) => $"{chinese}  /  {english}",
            "中英双语" => chinese ?? english ?? fallback,
            _ => chinese ?? english ?? fallback
        };
    }

    private string FormatLocalizedDescription(string? chinese, string? english)
    {
        return settings.ModConfigLanguage switch
        {
            "English" => english ?? chinese ?? "",
            "中英双语" when !string.IsNullOrWhiteSpace(chinese) && !string.IsNullOrWhiteSpace(english) && !chinese.Equals(english, StringComparison.OrdinalIgnoreCase) => $"{chinese}\n\n{english}",
            "中英双语" => chinese ?? english ?? "",
            _ => chinese ?? english ?? ""
        };
    }

    private static string CleanMinecraftFormatting(string value)
    {
        return System.Text.RegularExpressions.Regex.Replace(value, "§[0-9a-fk-or]", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
    }

    private static string ToSnakeCase(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value; var result = new System.Text.StringBuilder();
        for (var i = 0; i < value.Length; i++) { if (i > 0 && char.IsUpper(value[i]) && (char.IsLower(value[i - 1]) || char.IsDigit(value[i - 1]))) result.Append('_'); result.Append(char.ToLowerInvariant(value[i])); }
        return result.ToString().Replace('-', '_');
    }

    private static string HumanizeConfigName(string value)
    {
        if (ConfigCategoryNames.TryGetValue(value, out var translated)) return translated;
        if (string.IsNullOrWhiteSpace(value)) return value;
        var result = new System.Text.StringBuilder();
        for (var i = 0; i < value.Length; i++) { if (i > 0 && char.IsUpper(value[i]) && char.IsLower(value[i - 1])) result.Append(' '); result.Append(value[i]); }
        return result.ToString().Replace('_', ' ');
    }

    private void MarkModConfigDraftChanged() { modConfigProfileDirty = true; StatusText.Text = "Mod 配置已修改（尚未保存配置）"; }

    private void RefreshModConfigProfiles()
    {
        if (modConfigProfileCombo == null) return; Directory.CreateDirectory(ModConfigProfilesRoot);
        var names = Directory.EnumerateDirectories(ModConfigProfilesRoot).Select(Path.GetFileName).Where(x => !string.IsNullOrWhiteSpace(x)).Cast<string>().Order().ToList();
        if (!names.Contains(settings.ActiveModConfigProfile)) names.Insert(0, settings.ActiveModConfigProfile);
        EnsureModConfigScopes(settings.ActiveModConfigProfile); switchingModConfigProfile = true; modConfigProfileCombo.ItemsSource = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList(); modConfigProfileCombo.SelectedItem = settings.ActiveModConfigProfile; switchingModConfigProfile = false; RefreshModConfigScopeSelector();
    }

    private void ModConfigProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (switchingModConfigProfile || modConfigProfileCombo?.SelectedItem is not string name || name == settings.ActiveModConfigProfile) return;
        if (modConfigProfileDirty && AppDialog.Show(this, "当前 Mod 配置有尚未保存的修改。切换后这些草稿会丢失，仍要切换吗？", "未保存的 Mod 配置草稿", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) { switchingModConfigProfile = true; modConfigProfileCombo.SelectedItem = settings.ActiveModConfigProfile; switchingModConfigProfile = false; return; }
        modConfigProfileDirty = false; settings.ActiveModConfigProfile = name; EnsureModConfigScopes(name); SettingsStore.Save(settings); RefreshModConfigScopeSelector(true); RefreshModConfigPage();
    }

    private void AddModConfigProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = PromptForProfileName("新建 Mod 配置", "新的 Mod 配置"); if (string.IsNullOrWhiteSpace(name)) return; settings.ActiveModConfigProfile = name; EnsureModConfigScopes(name); SettingsStore.Save(settings); RefreshModConfigProfiles(); RefreshModConfigScopeSelector(); RefreshModConfigPage(); StatusText.Text = "新 Mod 配置尚未保存";
    }

    private void RenameModConfigProfile_Click(object sender, RoutedEventArgs e)
    {
        var old = settings.ActiveModConfigProfile; var name = PromptForProfileName("重命名 Mod 配置", old); if (string.IsNullOrWhiteSpace(name) || name == old) return;
        var oldPath = Path.Combine(ModConfigProfilesRoot, SafeProfileName(old)); var newPath = Path.Combine(ModConfigProfilesRoot, SafeProfileName(name)); if (Directory.Exists(oldPath) && !Directory.Exists(newPath)) Directory.Move(oldPath, newPath); if (settings.ModConfigScopes.Remove(old, out var scopes)) settings.ModConfigScopes[name] = scopes; if (settings.ActiveModConfigScopeIds.Remove(old, out var scopeId)) settings.ActiveModConfigScopeIds[name] = scopeId; settings.ActiveModConfigProfile = name; SettingsStore.Save(settings); RefreshModConfigProfiles(); RefreshModConfigScopeSelector();
    }

    private void DeleteModConfigProfile_Click(object sender, RoutedEventArgs e) => DeleteModConfigProfile(settings.ActiveModConfigProfile);

    private void DeleteModConfigProfile(string name)
    {
        var names = Directory.Exists(ModConfigProfilesRoot)
            ? Directory.EnumerateDirectories(ModConfigProfilesRoot).Select(Path.GetFileName).Where(name => !string.IsNullOrWhiteSpace(name)).Cast<string>().Append(settings.ActiveModConfigProfile).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList()
            : [settings.ActiveModConfigProfile];
        if (names.Count <= 1) { AppDialog.Show(this, "至少需要保留一套 Mod 配置。", "无法删除", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        if (AppDialog.Show(this, $"确定删除 Mod 配置“{name}”及其已保存的全部草稿吗？", "删除 Mod 配置", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            var path = Path.Combine(ModConfigProfilesRoot, SafeProfileName(name));
            if (Directory.Exists(path)) { MakeTreeWritable(path); Directory.Delete(path, true); }
            var active = name.Equals(settings.ActiveModConfigProfile, StringComparison.OrdinalIgnoreCase);
            settings.ModConfigScopes.Remove(name);
            settings.ActiveModConfigScopeIds.Remove(name);
            if (active) settings.ActiveModConfigProfile = names.First(candidate => !candidate.Equals(name, StringComparison.OrdinalIgnoreCase));
            SettingsStore.Save(settings);
            RefreshModConfigProfiles();
            if (active) { RefreshModConfigScopeSelector(true); RefreshModConfigPage(); }
            StatusText.Text = $"已删除 Mod 配置：{name}";
        }
        catch (Exception ex)
        {
            AppDialog.Show(this, $"删除 Mod 配置失败：\n{ex.Message}", "删除失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveModConfigProfile_Click(object sender, RoutedEventArgs e)
    {
        if (modConfigDrafts.Count == 0) return;
        var root = EditingModConfigProfileRoot;
        var staged = root + $".staged-{Guid.NewGuid():N}";
        var previous = root + $".previous-{Guid.NewGuid():N}";
        try
        {
            if (Directory.Exists(root)) CopyDirectory(root, staged);
            else Directory.CreateDirectory(staged);
            var environment = DetectInstanceEnvironment();
            var manifest = new ModConfigProfileManifest { MinecraftVersion = environment.Version, Loader = environment.Loader };
            var oldManifest = ReadModConfigManifest(root);
            if (oldManifest != null)
                foreach (var item in oldManifest.Mods)
                {
                    if (string.IsNullOrWhiteSpace(item.Value.MinecraftVersion))
                        item.Value.MinecraftVersion = oldManifest.MinecraftVersion;
                    manifest.Mods[item.Key] = item.Value;
                }
            foreach (var draft in modConfigDrafts)
            {
                var installedMod = FindInstalledMod(draft.Definition);
                manifest.Mods[draft.Definition.Id] = new ModConfigProfileMod { ModId = installedMod?.Id ?? draft.Definition.Id, ModVersion = installedMod?.Version ?? "", Loader = environment.Loader, MinecraftVersion = environment.Version };
                var destination = Path.Combine(staged, draft.Definition.Id);
                if (Directory.Exists(destination)) { MakeTreeWritable(destination); Directory.Delete(destination, true); }
                Directory.CreateDirectory(destination);
                if (draft.CarpetRules != null)
                {
                    SaveCarpetRuleProfile(draft.CarpetRules, Path.Combine(destination, "carpet-rules.json"));
                    continue;
                }
                if (draft.IsAutoDiscovered)
                {
                    var filesRoot = Path.Combine(destination, "files");
                    foreach (var file in draft.ConfigFiles.Where(File.Exists))
                    {
                        var relative = Path.GetRelativePath(instance, file); var target = Path.Combine(filesRoot, relative); Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file, target, true); MakeFileWritable(target);
                    }
                    if (draft.Json != null)
                    {
                        var primarySource = Directory.Exists(draft.SourcePath) ? Path.Combine(draft.SourcePath, draft.Definition.PrimaryJson) : draft.SourcePath;
                        var primaryTarget = Path.Combine(filesRoot, Path.GetRelativePath(instance, primarySource)); Directory.CreateDirectory(Path.GetDirectoryName(primaryTarget)!);
                        WriteDraftJson(draft, primaryTarget);
                    }
                    continue;
                }
                if (Directory.Exists(draft.SourcePath)) CopyDirectory(draft.SourcePath, destination); else { var target = Path.Combine(destination, Path.GetFileName(draft.SourcePath)); File.Copy(draft.SourcePath, target, true); MakeFileWritable(target); }
                var primary = draft.Definition.PrimaryJson.Length > 0 ? Path.Combine(destination, draft.Definition.PrimaryJson) : Path.Combine(destination, Path.GetFileName(draft.SourcePath));
                if (draft.Json != null) WriteDraftJson(draft, primary);
            }
            File.WriteAllText(Path.Combine(staged, "profile-manifest.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            SettingsStore.Save(settings);
            if (Directory.Exists(root)) Directory.Move(root, previous);
            try { Directory.Move(staged, root); }
            catch
            {
                if (Directory.Exists(previous)) Directory.Move(previous, root);
                throw;
            }
            DeleteModConfigStagingDirectory(previous);
            RefreshModConfigProfiles(); modConfigProfileDirty = false; StatusText.Text = $"已保存 Mod 配置：{settings.ActiveModConfigProfile}";
        }
        catch (Exception ex)
        {
            StatusText.Text = "保存 Mod 配置草稿失败，原配置未被修改";
            AppDialog.Show($"保存 Mod 配置草稿失败：\n{ex.Message}\n\n游戏实例中的原配置没有被修改。", "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { DeleteModConfigStagingDirectory(staged); }
    }

    private static void DeleteModConfigStagingDirectory(string directory)
    {
        try
        {
            if (!Directory.Exists(directory)) return;
            MakeTreeWritable(directory);
            Directory.Delete(directory, true);
        }
        catch (IOException ex) { AppLog.Error("清理 Mod 配置临时目录失败", ex); }
        catch (UnauthorizedAccessException ex) { AppLog.Error("清理 Mod 配置临时目录失败", ex); }
    }

    private static void WriteDraftJson(ModConfigDraft draft, string target)
    {
        if (draft.Json == null) return;
        StoreDiscoveredHotkeys(draft.Json, draft.Definition.Id, draft.HotkeyOverrides);
        foreach (var item in draft.BooleanOverrides)
        {
            var option = draft.DiscoveredOptions.FirstOrDefault(candidate => candidate.Key.Equals(item.Key, StringComparison.OrdinalIgnoreCase)); if (option == null) continue;
            var category = draft.Json[option.Category] as JsonObject ?? new JsonObject(); draft.Json[option.Category] = category;
            var usesValueWrapper = category.Any(pair => pair.Value is JsonObject wrapper && wrapper.Count == 1 && wrapper["value"] is JsonValue wrapped && wrapped.TryGetValue<bool>(out _));
            category[option.Key] = usesValueWrapper ? new JsonObject { ["value"] = item.Value } : JsonValue.Create(item.Value);
        }
        MakeFileWritable(target);
        File.WriteAllText(target, draft.Json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string DiscoveredHotkeyCategory(JsonObject config, string modId) =>
        modId == "tweakeroo" && config.ContainsKey("GenericHotkeys") ? "GenericHotkeys" : "Hotkeys";

    internal static void StoreDiscoveredHotkeys(JsonObject config, string modId, JsonObject overrides)
    {
        if (overrides.Count == 0) return;
        var category = DiscoveredHotkeyCategory(config, modId);
        if (config[category] is not JsonObject hotkeys) config[category] = hotkeys = new JsonObject();
        foreach (var item in overrides)
        {
            if (hotkeys[item.Key] is not JsonObject binding) hotkeys[item.Key] = binding = new JsonObject();
            binding["keys"] = item.Value?.DeepClone();
        }
    }

    private static void MakeFileWritable(string path)
    {
        if (!File.Exists(path)) return;
        var attributes = File.GetAttributes(path);
        var blockedAttributes = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System;
        if ((attributes & blockedAttributes) != 0) File.SetAttributes(path, attributes & ~blockedAttributes);
    }

    private static void MakeTreeWritable(string path)
    {
        if (!Directory.Exists(path)) return;
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)) MakeFileWritable(file);
    }

    private void LoadModConfigProfileDraft()
    {
        var root = EditingModConfigProfileRoot;
        var profileExists = Directory.Exists(root);
        modConfigViewCache.Clear();
        foreach (var draft in modConfigDrafts)
        {
            if (draft.CarpetRules != null)
            {
                var profileFile = Path.Combine(root, draft.Definition.Id, "carpet-rules.json");
                if (File.Exists(profileFile)) LoadCarpetRuleProfile(draft.CarpetRules, profileFile);
                continue;
            }
            if (draft.IsAutoDiscovered)
            {
                var source = Directory.Exists(draft.SourcePath) ? Path.Combine(draft.SourcePath, draft.Definition.PrimaryJson) : draft.SourcePath;
                var profileFile = Path.Combine(root, draft.Definition.Id, "files", Path.GetRelativePath(instance, source));
                if (!File.Exists(profileFile)) profileFile = Path.Combine(root, draft.Definition.Id, "files", Path.GetRelativePath(Path.Combine(instance, "config"), source));
                if (File.Exists(profileFile) && TryReadJsonObject(profileFile, out var profileJson)) draft.Json = profileJson;
                continue;
            }
            var folder = Path.Combine(root, draft.Definition.Id); var primary = draft.Definition.PrimaryJson.Length > 0 ? Path.Combine(folder, draft.Definition.PrimaryJson) : Path.Combine(folder, Path.GetFileName(draft.SourcePath));
            if (File.Exists(primary) && TryReadJsonObject(primary, out var primaryJson)) draft.Json = primaryJson;
        }
        RenderSelectedModConfigSafely();
        StatusText.Text = profileExists ? $"已还原 Mod 配置草稿：{settings.ActiveModConfigProfile}" : $"配置尚未保存，当前显示实例默认值：{settings.ActiveModConfigProfile}";
    }

    private void ApplySelectedModConfig_Click(object sender, RoutedEventArgs e)
    {
        if (modConfigModList?.SelectedItem is ModConfigDraft draft) ApplyModConfigProfile(draft.Definition.Id);
    }

    private void ApplyAllModConfigs_Click(object sender, RoutedEventArgs e) => ApplyModConfigProfile();

    private void PreviewModConfigMigration_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(instance) || isApplying) return;
        var profileRoot = ResolvedModConfigProfileRoot; var manifest = ReadModConfigManifest(profileRoot); var environment = DetectInstanceEnvironment();
        var exact = 0; var semantic = 0; var structured = 0; var skipped = 0; var details = new List<string>();
        foreach (var draft in modConfigDrafts)
        {
            var source = Path.Combine(profileRoot, draft.Definition.Id); if (!Directory.Exists(source)) continue;
            if (draft.CarpetRules != null) { semantic++; details.Add($"✓ {draft.Definition.DisplayName}：按目标规则名迁移"); continue; }
            var installed = FindInstalledMod(draft.Definition); if (installed == null) { skipped++; details.Add($"○ {draft.Definition.DisplayName}：目标实例未安装"); continue; }
            ModConfigProfileMod? saved = null; manifest?.Mods.TryGetValue(draft.Definition.Id, out saved);
            var same = saved != null && DefinitionMatchesInstalled(saved.ModId, installed) && saved.ModVersion.Equals(installed.Version, StringComparison.OrdinalIgnoreCase) && saved.Loader.Equals(environment.Loader, StringComparison.OrdinalIgnoreCase);
            if (same) { exact++; details.Add($"✓ {draft.Definition.DisplayName}：版本与加载器完全匹配"); continue; }
            if (draft.Definition.Id.Equals("inventoryprofilesnext", StringComparison.OrdinalIgnoreCase)) { semantic++; details.Add($"↔ {draft.Definition.DisplayName}：按目标 JAR 功能语义转换"); continue; }
            var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).ToList();
            if (files.Any(file => Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase) || new[] { ".toml", ".properties", ".cfg", ".conf", ".yml", ".yaml" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))) { structured++; details.Add($"↔ {draft.Definition.DisplayName}：按目标现有字段合并"); }
            else { skipped++; details.Add($"○ {draft.Definition.DisplayName}：没有可安全迁移的结构化文件"); }
        }
        var scope = ResolveModConfigScope(); var header = $"目标：Minecraft {environment.Version} / {environment.Loader}\n匹配范围：{scope.Name}（{CompatibilityScopes.Describe(scope)}）\n完全匹配 {exact} · 语义转换 {semantic} · 结构合并 {structured} · 跳过 {skipped}";
        AppDialog.Show(this, header + "\n\n" + string.Join("\n", details.Take(20)) + (details.Count > 20 ? $"\n…另有 {details.Count - 20} 项" : ""), "迁移兼容性检查", MessageBoxButton.OK, skipped > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    private bool ApplyModConfigProfile(string? selectedModId = null, PendingModApplication? pending = null, string? queuedInstance = null)
    {
        var targetInstance = queuedInstance ?? instance;
        if (string.IsNullOrWhiteSpace(targetInstance) || isApplying) return false;
        ModConfigApplySnapshot? snapshot = null;
        try
        {
            EnsureMinecraftClientClosedBeforeApplying();
            if (pending == null && !MinecraftConfig.HasInitializedClientOptions(MinecraftConfig.ReadOptions(targetInstance)))
            {
                StatusText.Text = "等待 Minecraft 首次初始化";
                if (pending == null && AppDialog.Show(this, "是否在首次正常退出后自动应用已保存的 Mod 方案？", "实例尚未初始化",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    QueueModApplication(selectedModId);
                return false;
            }
            var targetMods = MinecraftConfig.ScanMods(targetInstance);
            if (pending == null && !modConfigProfileDirty)
            {
                mods = targetMods;
                RefreshModConfigPage();
            }
            var detected = pending == null ? modConfigDrafts : DiscoverModConfigDrafts(targetInstance, targetMods, includeEditors: false).ToList();
            var drafts = detected.Where(draft => selectedModId == null || draft.Definition.Id == selectedModId);
            snapshot = new ModConfigApplySnapshot(Path.Combine(SettingsStore.Root, "backups", $"mod-config-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}")); activeModConfigSnapshot = snapshot;
            var targetEnvironment = DetectInstanceEnvironment(targetInstance, targetMods);
            var selectedScope = pending == null ? ResolveModConfigScope() : CompatibilityScopes.Resolve(pending.Scopes, targetEnvironment.Version, targetEnvironment.Loader);
            var profileRoot = pending == null ? ResolvedModConfigProfileRoot : pending.ScopeRoot(PendingDirectory, selectedScope);
            var applied = 0; var merged = 0; var skipped = 0;
            var missing = 0;
            bool TryApplyExisting(string source, string target, bool exact, string id, ModInfo? mod, out bool wasMerged)
            {
                wasMerged = false;
                if (!File.Exists(target)) { missing++; return false; }
                if (TryApplyVersionAwareConfigFile(source, target, exact, id, mod, out wasMerged)) return true;
                skipped++;
                return false;
            }
            var manifest = ReadModConfigManifest(profileRoot);
            var configRoots = EnumerateConfigRoots(targetInstance)
                .Concat([Path.Combine(targetInstance, "config"), Path.Combine(targetInstance, "defaultconfigs")])
                .Select(root => Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar).ToArray();
            foreach (var draft in drafts)
            {
                var source = Path.Combine(profileRoot, draft.Definition.Id); if (!Directory.Exists(source) || !draft.IsDetected) continue;
                var installedMod = FindInstalledMod(draft.Definition, targetMods);
                if (installedMod == null && draft.CarpetRules == null) { skipped++; continue; }
                ModConfigProfileMod? sourceMod = null;
                manifest?.Mods.TryGetValue(draft.Definition.Id, out sourceMod);
                var exactModId = sourceMod != null && DefinitionMatchesInstalled(sourceMod.ModId, installedMod);
                var exactModVersion = sourceMod != null && !string.IsNullOrWhiteSpace(sourceMod.ModVersion) && sourceMod.ModVersion.Equals(installedMod?.Version, StringComparison.OrdinalIgnoreCase);
                var exactLoader = sourceMod != null && !string.IsNullOrWhiteSpace(sourceMod.Loader) && sourceMod.Loader.Equals(targetEnvironment.Loader, StringComparison.OrdinalIgnoreCase);
                var recordedMinecraft = string.IsNullOrWhiteSpace(sourceMod?.MinecraftVersion) ? manifest?.MinecraftVersion : sourceMod.MinecraftVersion;
                var exactMinecraft = !string.IsNullOrWhiteSpace(recordedMinecraft)
                    && recordedMinecraft.Equals(targetEnvironment.Version, StringComparison.OrdinalIgnoreCase);
                var exactCompatibility = exactModId && exactModVersion && exactLoader && exactMinecraft;
                if (draft.CarpetRules != null)
                {
                    var profileFile = Path.Combine(source, "carpet-rules.json");
                    if (!File.Exists(profileFile)) continue;
                    LoadCarpetRuleProfile(draft.CarpetRules, profileFile);
                    ApplyCarpetRuleProfile(draft.CarpetRules, targetInstance);
                    applied++;
                    continue;
                }
                if (draft.IsAutoDiscovered)
                {
                    var filesRoot = Path.Combine(source, "files"); if (!Directory.Exists(filesRoot)) continue;
                    var modApplied = false;
                    foreach (var profileFile in Directory.EnumerateFiles(filesRoot, "*", SearchOption.AllDirectories))
                    {
                        var relative = Path.GetRelativePath(filesRoot, profileFile);
                        var target = manifest is { FormatVersion: >= 2 } ? Path.Combine(targetInstance, relative) : Path.Combine(targetInstance, "config", relative);
                        if (!IsSupportedConfigFile(target) || !configRoots.Any(root => Path.GetFullPath(target).StartsWith(root, StringComparison.OrdinalIgnoreCase)))
                        {
                            skipped++;
                            continue;
                        }
                        if (TryApplyExisting(profileFile, target, exactCompatibility, draft.Definition.Id, installedMod, out var wasMerged)) { modApplied = true; if (wasMerged) merged++; }
                    }
                    if (modApplied) applied++; continue;
                }
                var knownModApplied = false;
                if (Directory.Exists(draft.SourcePath))
                {
                    foreach (var profileFile in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                    {
                        if (Path.GetFileName(profileFile).Equals("profile-manifest.json", StringComparison.OrdinalIgnoreCase)) continue;
                        var target = Path.Combine(draft.SourcePath, Path.GetRelativePath(source, profileFile));
                        if (TryApplyExisting(profileFile, target, exactCompatibility, draft.Definition.Id, installedMod, out var wasMerged)) { knownModApplied = true; if (wasMerged) merged++; }
                    }
                }
                else
                {
                    var profileFile = Path.Combine(source, Path.GetFileName(draft.SourcePath)); if (!File.Exists(profileFile)) continue;
                    if (!TryApplyExisting(profileFile, draft.SourcePath, exactCompatibility, draft.Definition.Id, installedMod, out var wasMerged)) continue;
                    knownModApplied = true;
                    if (wasMerged) merged++;
                }
                if (knownModApplied) applied++;
            }
            if (detected.Count == 0)
            {
                StatusText.Text = "还没有检测到可编辑的 Mod 配置";
                ShowToast("还没有检测到 Mod 配置", "部分 Mod 要在游戏中打开设置或进入世界后才生成配置。生成后退出游戏，再直接点应用。", false, 5200);
            }
            else
            {
                StatusText.Text = $"已按“{selectedScope.Name}”适配 {applied} 个 Mod，合并 {merged} 个文件，{missing} 个尚未生成，{skipped} 个不兼容";
                var detail = missing > 0 ? $"{missing} 个目标文件尚未生成。请在游戏内触发生成，退出后再应用。" : $"跳过 {skipped} 个不兼容文件。";
                ShowToast(applied == 0 ? "没有可应用的 Mod 配置" : "Mod 配置已适配",
                    $"{selectedScope.Name} · 已应用 {applied} 个 Mod。{detail}", applied > 0, 5200);
            }
            activeModConfigSnapshot = null;
            return applied > 0;
        }
        catch (Exception ex)
        {
            var rollbackFailed = false;
            try { snapshot?.Rollback(); }
            catch (Exception rollbackError) { rollbackFailed = true; ex = new AggregateException(ex, rollbackError); }
            AppLog.Error("应用 Mod 配置失败", ex);
            activeModConfigSnapshot = null;
            StatusText.Text = "应用 Mod 配置失败";
            ShowToast(rollbackFailed ? "Mod 配置覆盖失败，部分文件无法回滚" : "Mod 配置覆盖失败", ex.Message, false, 5200);
            return false;
        }
    }

    private ModInfo? FindInstalledMod(ModConfigDefinition definition) => FindInstalledMod(definition, mods);

    private static ModInfo? FindInstalledMod(ModConfigDefinition definition, Dictionary<string, ModInfo> installedMods) =>
        installedMods.Values.FirstOrDefault(mod => ModIdMatches(definition.Id, mod.Id)) ??
        installedMods.Values.FirstOrDefault(mod => definition.Aliases.Any(alias => ModIdMatches(alias, mod.Id)));
    private static bool DefinitionMatchesInstalled(string sourceModId, ModInfo? installedMod) => installedMod != null && ModIdMatches(sourceModId, installedMod.Id);

    private static ModConfigProfileManifest? ReadModConfigManifest(string profileRoot)
    {
        try
        {
            var path = Path.Combine(profileRoot, "profile-manifest.json");
            return File.Exists(path) ? JsonSerializer.Deserialize<ModConfigProfileManifest>(File.ReadAllText(path)) : null;
        }
        catch { return null; }
    }

    private bool TryApplyVersionAwareConfigFile(string profileFile, string target, bool exactBinaryCompatibility, string modId, ModInfo? installedMod, out bool merged)
    {
        merged = false;
        var extension = Path.GetExtension(profileFile);
        if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryReadJsonObject(profileFile, out var sourceJson) || sourceJson == null) return false;
            var schemaValidated = TryAdaptConfigForTarget(modId, installedMod, sourceJson, out var adaptedSource);
            if (!TryReadJsonObject(target, out var targetJson) || targetJson == null) return false;
            var output = (JsonObject)targetJson.DeepClone();
            if (!MergeCompatibleJson(output, adaptedSource, exactBinaryCompatibility || schemaValidated)) return false;
            if (JsonNode.DeepEquals(output, targetJson)) return true;
            merged = true;
            BackupModConfig(target); Directory.CreateDirectory(Path.GetDirectoryName(target)!); MakeFileWritable(target);
            File.WriteAllText(target, output.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        if (ConfigFileMigration.TryMerge(profileFile, target, out var mergedText, out var changed))
        {
            if (changed == 0) return true;
            BackupModConfig(target); MakeFileWritable(target); File.WriteAllText(target, mergedText, new UTF8Encoding(false)); merged = true; return true;
        }
        if (!exactBinaryCompatibility || !File.Exists(target)) return false;
        BackupModConfig(target); MakeFileWritable(target); File.Copy(profileFile, target, true); return true;
    }

    private static bool TryAdaptConfigForTarget(string modId, ModInfo? installedMod, JsonObject source, out JsonObject adapted)
    {
        adapted = (JsonObject)source.DeepClone();
        if (!modId.Equals("inventoryprofilesnext", StringComparison.OrdinalIgnoreCase) || installedMod == null || !File.Exists(installedMod.JarPath)) return false;
        var schema = ReadInventoryProfilesSchema(installedMod.JarPath);
        if (schema.Count == 0) return false;
        var values = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in source.Where(item => item.Value is JsonObject))
            foreach (var option in ((JsonObject)category.Value!).Where(item => !IsConfigMetadataKey(item.Key))) values[NormalizeSemanticOptionName(option.Key)] = option.Value?.DeepClone();
        var rebuilt = new JsonObject();
        foreach (var item in values)
        {
            if (!schema.TryGetValue(item.Key, out var targetCategory)) continue;
            var category = rebuilt[targetCategory] as JsonObject ?? new JsonObject(); rebuilt[targetCategory] = category;
            category[item.Key] = item.Value?.DeepClone();
        }
        adapted = rebuilt;
        return true;
    }

    private static Dictionary<string, string> ReadInventoryProfilesSchema(string jarPath)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Features", "ModSettings", "GuiSettings", "LockedSlotsSettings", "AutoRefillSettings", "EditProfiles", "Hotkeys", "ScrollSettings", "Tweaks" };
        try
        {
            using var archive = ZipFile.OpenRead(jarPath);
            foreach (var entry in archive.Entries.Where(entry => entry.FullName.StartsWith("org/anti_ad/mc/ipnext/config/", StringComparison.Ordinal) && entry.FullName.EndsWith(".class", StringComparison.OrdinalIgnoreCase)))
            {
                var category = Path.GetFileNameWithoutExtension(entry.Name); if (!categories.Contains(category) || category.Contains('$')) continue;
                using var stream = entry.Open(); using var memory = new MemoryStream(); stream.CopyTo(memory);
                var constants = Encoding.Latin1.GetString(memory.ToArray());
                foreach (Match match in Regex.Matches(constants, @"get([A-Z][A-Z0-9_]{2,})"))
                {
                    var option = NormalizeSemanticOptionName(match.Groups[1].Value);
                    if (option.Length > 2) result[option] = category;
                }
            }
        }
        catch { }
        return result;
    }

    private static string NormalizeSemanticOptionName(string value) => value.Trim().ToLowerInvariant();
    private static bool IsConfigMetadataKey(string key) => key.StartsWith('_') || key.Equals("version", StringComparison.OrdinalIgnoreCase);

    internal static bool MergeCompatibleJson(JsonObject target, JsonObject source, bool allowMissing)
    {
        var matched = false;
        foreach (var item in source)
        {
            if (!target.TryGetPropertyValue(item.Key, out var targetValue))
            {
                if (allowMissing) { target[item.Key] = item.Value?.DeepClone(); matched = true; }
                continue;
            }
            if (targetValue is JsonObject targetObject && item.Value is JsonObject sourceObject) { matched |= MergeCompatibleJson(targetObject, sourceObject, allowMissing); continue; }
            if (AreJsonValueKindsCompatible(targetValue, item.Value)) { target[item.Key] = item.Value?.DeepClone(); matched = true; }
        }
        return matched;
    }

    private static bool AreJsonValueKindsCompatible(JsonNode? target, JsonNode? source)
    {
        if (target == null || source == null) return target == null && source == null;
        if (target is JsonArray && source is JsonArray) return true;
        if (target is JsonObject || source is JsonObject) return false;
        try
        {
            using var targetDocument = JsonDocument.Parse(target.ToJsonString()); using var sourceDocument = JsonDocument.Parse(source.ToJsonString());
            var left = targetDocument.RootElement.ValueKind; var right = sourceDocument.RootElement.ValueKind;
            if (left is JsonValueKind.True or JsonValueKind.False)
                return right is JsonValueKind.True or JsonValueKind.False;
            return left == right;
        }
        catch { return false; }
    }

    private void BackupModConfig(string path)
    {
        activeModConfigSnapshot?.Capture(path);
        if (File.Exists(path)) { MakeFileWritable(path + ".mcprofilestudio.bak"); File.Copy(path, path + ".mcprofilestudio.bak", true); }
        else if (Directory.Exists(path)) { var primaryFiles = Directory.EnumerateFiles(path, "*.json", SearchOption.TopDirectoryOnly); foreach (var file in primaryFiles) { MakeFileWritable(file + ".mcprofilestudio.bak"); File.Copy(file, file + ".mcprofilestudio.bak", true); } }
    }

    private sealed class ModConfigApplySnapshot(string backupRoot)
    {
        private readonly Dictionary<string, string?> files = new(StringComparer.OrdinalIgnoreCase);
        public void Capture(string path)
        {
            path = Path.GetFullPath(path); if (files.ContainsKey(path)) return;
            if (!File.Exists(path)) { files[path] = null; return; }
            Directory.CreateDirectory(backupRoot);
            var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(path))) + Path.GetExtension(path);
            var backup = Path.Combine(backupRoot, name); File.Copy(path, backup, true); files[path] = backup;
        }
        public void Rollback()
        {
            foreach (var item in files.Reverse())
            {
                if (item.Value == null) { if (File.Exists(item.Key)) File.Delete(item.Key); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(item.Key)!); MakeFileWritable(item.Key); File.Copy(item.Value, item.Key, true);
            }
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Where(file => !file.EndsWith(".mcprofilestudio.bak", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".mcprofilestudio.tmp", StringComparison.OrdinalIgnoreCase))) File.Copy(file, Path.Combine(destination, Path.GetRelativePath(source, file)), true);
    }

    private static string SafeProfileName(string value)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) value = value.Replace(c, '_'); return value.Trim();
    }
}
