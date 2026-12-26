using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using PCLLF.Wpf.Glass;
using PCLLF.Wpf.Motion;

namespace McProfileStudio;

public partial class MainWindow
{
    private Grid? previewSettingsPage;

    private void BuildPreviewPages()
    {
        if (HomePage.Children.OfType<ScrollViewer>().FirstOrDefault()?.Content is not StackPanel oldHome ||
            FindLogicalParent<Grid>(HomePage) is not { } host) return;

        var counters = oldHome.Children.OfType<UniformGrid>().Single();
        oldHome.Children.Remove(counters);
        if (favoriteHomeCard != null) oldHome.Children.Remove(favoriteHomeCard);
        HomePage.Children.Clear();

        var workspace = new Grid();
        workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(208) });
        workspace.ColumnDefinitions.Add(new ColumnDefinition());
        var instanceDeck = new Grid();
        instanceDeck.RowDefinitions.Add(new RowDefinition { Height = new GridLength(54) });
        instanceDeck.RowDefinitions.Add(new RowDefinition());
        instanceDeck.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        var deckHeader = PreviewText("当前实例", 20);
        deckHeader.Margin = new Thickness(10, 18, 0, 0);
        instanceDeck.Children.Add(deckHeader);
        var instanceStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        instanceStack.Children.Add(new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(PreviewTheme.LogoUri),
            Width = 52, Height = 52, Margin = new Thickness(0, 0, 0, 10)
        });
        var instanceName = PreviewText("", 18);
        instanceName.TextAlignment = TextAlignment.Center;
        instanceName.TextTrimming = TextTrimming.CharacterEllipsis;
        instanceName.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = InstanceLabel, Converter = new PreviewInstanceName() });
        instanceStack.Children.Add(instanceName);
        var instancePath = new TextBlock
        {
            Foreground = (Brush)FindResource("GlassSecondaryTextBrush"), TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0)
        };
        instancePath.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = InstanceLabel });
        instanceStack.Children.Add(instancePath);
        var choose = PreviewAction("选择实例", PickInstance_Click, true);
        choose.HorizontalAlignment = HorizontalAlignment.Center;
        choose.Margin = new Thickness(0, 14, 0, 0);
        instanceStack.Children.Add(choose);
        Grid.SetRow(instanceStack, 1);
        instanceDeck.Children.Add(instanceStack);
        var deckActions = new DockPanel { LastChildFill = false };
        deckActions.Children.Add(PreviewIconAction("IconSettings", "软件设置", (_, _) => { if (FindNavButton("6") is { } nav) nav.IsChecked = true; }, Dock.Right));
        Grid.SetRow(deckActions, 2);
        instanceDeck.Children.Add(deckActions);
        var deckCard = PreviewCard(instanceDeck, new Thickness(0));
        deckCard.Padding = new Thickness(12, 0, 12, 0);
        workspace.Children.Add(deckCard);

        var overview = new StackPanel();
        overview.Children.Add(PreviewText("实例概览", 21));
        counters.Margin = new Thickness(0, 14, 0, 0);
        overview.Children.Add(counters);
        var shortcuts = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        foreach (var (label, tag) in new[] { ("资源包排序", "1"), ("光影包", "2"), ("可视化键位", "3"), ("Mod 配置", "4") })
        {
            var button = PreviewAction(label, (_, _) => { if (FindNavButton(tag) is { } nav) nav.IsChecked = true; });
            button.Margin = new Thickness(0, 0, 8, 8);
            shortcuts.Children.Add(button);
        }
        overview.Children.Add(shortcuts);
        if (favoriteHomeCard != null)
        {
            StylePreviewCard(favoriteHomeCard);
            if (FindButtonByContent(favoriteHomeCard, "下载源设置") is { } settingsButton)
                settingsButton.Visibility = Visibility.Collapsed;
            overview.Children.Add(favoriteHomeCard);
        }
        var overviewCard = PreviewCard(PreviewScroll(overview, new Thickness(0)), new Thickness(12, 0, 0, 0));
        Grid.SetColumn(overviewCard, 1);
        workspace.Children.Add(overviewCard);
        HomePage.Children.Add(workspace);

        previewSettingsPage = new Grid { Visibility = Visibility.Collapsed };
        var libraries = new StackPanel();
        libraries.Children.Add(PreviewSettingRow("资源包库", "用于资源包排序与应用的固定目录。", "更改目录", PickPackLibrary_Click));
        libraries.Children.Add(PreviewSettingRow("光影包库", "用于管理光影包和预览图的固定目录。", "更改目录", PickShaderLibrary_Click));
        var currentPaths = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = PreviewTheme.Brush("#B7BBBB") };
        currentPaths.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = LibrarySummary });
        libraries.Children.Add(PreviewCard(currentPaths, new Thickness(0)));
        var sources = new StackPanel();
        sources.Children.Add(PreviewSettingRow("下载源凭据", "配置 CurseForge API Key 和可选的 GitHub Token。", "打开设置", ConfigureMarketplace_Click));
        var backup = new StackPanel();
        backup.Children.Add(PreviewSettingRow("WebDAV", "连接服务器，上传或恢复软件配置与固定库。", "打开云备份", OpenWebDav_Click));
        if (cloudBackupSummary != null)
        {
            var lastBackup = new TextBlock { Foreground = PreviewTheme.Brush("#B7BBBB") };
            lastBackup.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = cloudBackupSummary });
            backup.Children.Add(PreviewCard(lastBackup, new Thickness(0)));
        }
        var diagnostics = PreviewSettingRow("诊断日志", "导出脱敏日志和软件设置摘要。", "导出诊断包", ExportLogs_Click);
        var appearance = new StackPanel();
        appearance.Children.Add(PreviewSettingRow("工作台壁纸", "为当前测试窗口选择图片或视频。", "选择文件", PickPreviewWallpaper));
        appearance.Children.Add(PreviewSettingRow("桌面磨砂", "恢复采样 Windows 桌面背景。", "恢复默认", ResetPreviewWallpaper));
        previewSettingsPage.Children.Add(BuildPreviewSections("设置",
        [
            ("固定目录", PreviewScroll(libraries)), ("下载来源", PreviewScroll(sources)),
            ("云备份", PreviewScroll(backup)), ("外观", PreviewScroll(appearance)), ("诊断", PreviewScroll(diagnostics))
        ]));
        host.Children.Add(previewSettingsPage);
        var settingsNav = new RadioButton { Tag = "6", Content = CreatePreviewNavContent("6", "设置"), Style = (Style)FindResource("PreviewNav") };
        settingsNav.Checked += Navigate;
        NavigationItems.Children.Add(settingsNav);
        settingsNav.GroupName = "PreviewNavigation";
        foreach (var nav in NavigationItems.Children.OfType<RadioButton>()) nav.GroupName = settingsNav.GroupName;

        ReflowPreviewResourcePages();
        UpdatePreviewPage(0);
    }

    private void UpdatePreviewPage(int index)
    {
        if (previewSettingsPage != null) previewSettingsPage.Visibility = index == 6 ? Visibility.Visible : Visibility.Collapsed;
        WorkspaceHeader.Visibility = index is 0 or 5 or 6 ? Visibility.Collapsed : Visibility.Visible;
        if (index == 6)
        {
            PageTitle.Text = "设置";
            PageSubtitle.Text = "固定目录、下载来源、云备份与诊断";
        }
    }

    private void ReflowPreviewResourcePages()
    {
        if (PacksPage.Children.OfType<StackPanel>().FirstOrDefault() is { } toolbar)
        {
            toolbar.Margin = new Thickness(0, 0, 0, 4);
            foreach (var list in PacksPage.Children.OfType<Border>())
            {
                list.Margin = new Thickness(0, 0, Grid.GetColumn(list) < 2 ? 8 : 0, 0);
                StylePreviewCard(list);
            }
        }

        ShadersPage.ColumnDefinitions[0].Width = new GridLength(228);
        ShaderList.ItemTemplate = (DataTemplate)FindResource("PreviewShaderRow");
        ShaderList.ItemContainerStyle = (Style)FindResource("PreviewShaderItem");
        var shaderListCard = ShadersPage.Children.OfType<Border>().Single(card => Grid.GetColumn(card) == 0);
        StylePreviewCard(shaderListCard);
        if (shaderListCard.Child is DockPanel listDock && listDock.Children[0] is StackPanel heading)
        {
            var hint = (TextBlock)heading.Children[1];
            hint.Text = "从列表选择要应用的光影。";
            hint.TextWrapping = TextWrapping.Wrap;
        }
        if (FindLogicalParent<Border>(SelectedShaderName) is { } shaderDetails)
        {
            StylePreviewCard(shaderDetails);
            var details = shaderDetails.Child as StackPanel ?? (shaderDetails.Child as ScrollViewer)?.Content as StackPanel;
            if (details != null)
            {
                var actions = details.Children.OfType<Button>().ToArray();
                if (actions.Length > 1)
                {
                    foreach (var button in actions) details.Children.Remove(button);
                    details.Children.Add(PreviewToolbar(actions[0], PreviewMore("光影包操作", actions[1..])));
                }
                if (shaderDetails.Child is StackPanel)
                {
                    shaderDetails.Child = null;
                    shaderDetails.Child = PreviewScroll(details, new Thickness(0));
                }
            }
            if (FindLogicalParent<Border>(ShaderPreview) is { } imageFrame)
            {
                imageFrame.Height = double.NaN;
                imageFrame.MinHeight = 180;
                imageFrame.MaxHeight = 340;
                imageFrame.SetBinding(HeightProperty, new Binding(nameof(ActualHeight))
                {
                    Source = ShadersPage,
                    Converter = new PreviewFraction(0.50)
                });
            }
        }

        if (KeysPage.Children.OfType<Border>().FirstOrDefault(card => Grid.GetRow(card) == 0) is { Child: Grid keyFilters } keyFilterCard)
        {
            keyFilters.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            keyFilters.ColumnDefinitions[1].Width = new GridLength(166);
            keyFilters.ColumnDefinitions[2].Width = new GridLength(142);
            keyFilters.ColumnDefinitions[3].Width = GridLength.Auto;
            keyFilterCard.Padding = new Thickness(10, 8, 10, 8);
            keyFilterCard.Margin = new Thickness(0, 0, 0, 8);
        }
        if (KeysPage.Children.OfType<Grid>().FirstOrDefault(grid => Grid.GetRow(grid) == 2) is { } lower)
        {
            var inspector = lower.Children.OfType<Border>().Single(card => Grid.GetColumn(card) == 1);
            lower.Children.Remove(inspector);
            lower.ColumnDefinitions.Clear();
            KeysPage.ColumnDefinitions.Add(new ColumnDefinition());
            KeysPage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(305) });
            Grid.SetColumnSpan(KeysPage.Children.OfType<Border>().First(card => Grid.GetRow(card) == 0), 2);
            Grid.SetRow(inspector, 1);
            Grid.SetRowSpan(inspector, 2);
            Grid.SetColumn(inspector, 1);
            inspector.Margin = new Thickness(12, 0, 0, 0);
            if (inspector.Child is ScrollViewer { Content: StackPanel editor })
                foreach (var button in editor.Children.OfType<Button>())
                    button.HorizontalAlignment = HorizontalAlignment.Left;
            KeysPage.Children.Add(inspector);
        }
    }

    private void ReflowPreviewModPages()
    {
        if (FindNavButton("6") is { } settingsNav && NavigationItems.Children.Contains(settingsNav))
        {
            NavigationItems.Children.Remove(settingsNav);
            NavigationItems.Children.Add(settingsNav);
        }
        foreach (var nav in NavigationItems.Children.OfType<RadioButton>()) nav.GroupName = "PreviewNavigation";
        if (modConfigsPage is { } config)
        {
            var actions = config.Children.OfType<Border>().Single(card => Grid.GetColumn(card) == 2);
            config.Children.Remove(actions);
            config.ColumnDefinitions.RemoveAt(2);
            config.ColumnDefinitions[0].Width = new GridLength(216);
            config.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            config.RowDefinitions.Add(new RowDefinition());
            foreach (var card in config.Children.OfType<Border>())
            {
                Grid.SetRow(card, 1);
                StylePreviewCard(card);
            }
            actions.Margin = new Thickness(0);
            StylePreviewCard(actions);
            actions.SetBinding(MaxHeightProperty, new Binding(nameof(ActualHeight))
            {
                Source = config,
                Converter = new PreviewFraction(.6)
            });
            var profile = new Expander
            {
                Header = PreviewText("方案管理与应用", 14),
                Content = actions,
                Margin = new Thickness(0, 0, 0, 12)
            };
            Grid.SetColumnSpan(profile, 2);
            config.Children.Add(profile);
        }
        if (favoriteModsPage is { } favorites)
        {
            var panels = favorites.Children.OfType<Border>().OrderBy(card => Grid.GetColumn(card)).ToArray();
            favorites.Children.Clear();
            favorites.ColumnDefinitions.Clear();
            var sections = new List<(string Label, UIElement Content)>();
            for (var index = 0; index < panels.Length; index++)
            {
                panels[index].Margin = new Thickness(0, 10, 0, 0);
                StylePreviewCard(panels[index]);
                sections.Add((index == 0 ? "搜索 Mod" : "收藏方案", panels[index]));
            }
            favorites.Children.Add(BuildPreviewSections("资源中心", sections));
        }
    }

    private static TextBlock PreviewText(string text, double size) =>
        new() { Text = text, FontSize = size, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold };

    private static WrapPanel PreviewToolbar(params FrameworkElement[] controls)
    {
        var toolbar = new WrapPanel();
        foreach (var control in controls)
        {
            control.Margin = new Thickness(0, 0, 6, 6);
            control.HorizontalAlignment = HorizontalAlignment.Left;
            control.VerticalAlignment = VerticalAlignment.Center;
            toolbar.Children.Add(control);
        }
        return toolbar;
    }

    private static StackPanel PreviewLabeledField(string title, Control control)
    {
        var field = new StackPanel { Orientation = Orientation.Horizontal };
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        control.Margin = new Thickness(0);
        field.Children.Add(label);
        field.Children.Add(control);
        return field;
    }

    private Button PreviewAction(string text, RoutedEventHandler handler, bool primary = false)
    {
        var button = new Button { Content = text };
        if (primary) button.Style = (Style)FindResource("PreviewPrimary");
        button.Click += handler;
        return button;
    }

    private Button PreviewIconAction(string icon, string label, RoutedEventHandler handler, Dock dock)
    {
        var button = PreviewAction(label, handler);
        button.Style = (Style)FindResource("GlassCircleButton");
        button.Width = button.Height = 38;
        button.Padding = new Thickness(10);
        button.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.Content = new System.Windows.Shapes.Path
        {
            Data = (Geometry)FindResource(icon),
            Style = (Style)FindResource("GlassPath")
        };
        DockPanel.SetDock(button, dock);
        return button;
    }

    private static Border PreviewCard(UIElement content, Thickness margin)
    {
        var card = new GlassSurface
        {
            Margin = margin, Padding = new Thickness(12), Child = content,
            TintOpacity = .72, HighlightOpacity = 0, PaintsWallpaper = false
        };
        StylePreviewCard(card);
        return card;
    }

    private static void StylePreviewCard(Border card)
    {
        card.SetResourceReference(Border.BackgroundProperty, "GlassCardBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "GlassOutlineBrush");
        card.BorderThickness = new Thickness(1);
        card.CornerRadius = new CornerRadius(12);
    }

    private Border PreviewSettingRow(string title, string description, string label, RoutedEventHandler handler)
    {
        var row = new DockPanel();
        var button = PreviewAction(label, handler);
        button.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        var copy = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        copy.Children.Add(PreviewText(title, 16));
        copy.Children.Add(new TextBlock { Text = description, Foreground = PreviewTheme.Brush("#B7BBBB"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        row.Children.Add(copy);
        return PreviewCard(row, new Thickness(0, 0, 0, 10));
    }

    private static ScrollViewer PreviewScroll(UIElement content, Thickness? margin = null)
    {
        var scroll = new ScrollViewer { Content = content, Margin = margin ?? new Thickness(0, 14, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SmoothScroll.SetIsEnabled(scroll, true);
        return scroll;
    }

    private Grid BuildPreviewSections(string title, IReadOnlyList<(string Label, UIElement Content)> sections)
    {
        var frame = new Grid();
        frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(176) });
        frame.ColumnDefinitions.Add(new ColumnDefinition());
        var menu = new DockPanel();
        var heading = PreviewText(title, 20);
        heading.Margin = new Thickness(6, 2, 0, 10);
        DockPanel.SetDock(heading, Dock.Top);
        menu.Children.Add(heading);
        var items = new ListBox
        {
            ItemsSource = sections.Select(section => section.Label),
            ItemContainerStyle = (Style)FindResource("PreviewSectionItem")
        };
        menu.Children.Add(items);
        frame.Children.Add(PreviewCard(menu, new Thickness(0, 0, 12, 0)));
        var pane = new DockPanel();
        var sectionTitle = PreviewText("", 20);
        sectionTitle.Margin = new Thickness(0, 4, 0, 6);
        DockPanel.SetDock(sectionTitle, Dock.Top);
        pane.Children.Add(sectionTitle);
        var presenter = new ContentControl();
        pane.Children.Add(presenter);
        Grid.SetColumn(pane, 1);
        frame.Children.Add(pane);
        items.SelectionChanged += (_, _) =>
        {
            if (items.SelectedIndex < 0) return;
            var section = sections[items.SelectedIndex];
            sectionTitle.Text = section.Label;
            presenter.Content = section.Content;
            if (presenter.IsLoaded)
                presenter.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                    new Action(() => { if (ReferenceEquals(presenter.Content, section.Content)) StaggeredEntrance.Play([section.Content]); }));
        };
        items.SelectedIndex = 0;
        return frame;
    }

    private sealed class PreviewFraction(double fraction) : IValueConverter
    {
        public object Convert(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => (double)value * fraction;
        public object ConvertBack(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
    }

    private sealed class PreviewInstanceName : IValueConverter
    {
        public object Convert(object value, Type type, object parameter, System.Globalization.CultureInfo culture) =>
            value is string path && !string.IsNullOrWhiteSpace(path) ? System.IO.Path.GetFileName(path.TrimEnd('\\', '/')) : "尚未选择";

        public object ConvertBack(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
    }
}
