using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCLLF.Wpf.Motion;

namespace McProfileStudio;

public partial class MainWindow
{
    private const string PreviewExpandedResource = "PreviewRailLabelVisibility";
    private bool previewRailExpanded;
    private ColumnDefinition? previewRailColumn;
    private Border? previewInstanceIconCard;
    private Image? previewInstanceIcon;
    private TextBlock? previewInstanceName;
    private SpringMotion? previewInstanceMotion;

    private void InitializePreviewLayout()
    {
        Title = PreviewTheme.DisplayName;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/fangxu.ico"));
        if (WindowEdition.Parent is StackPanel branding) branding.Visibility = Visibility.Collapsed;
        Width = 1260;
        Height = 800;
        WindowBackdrop.Background = (Brush)FindResource("GlassWindowBrush");
        BackdropShade.Visibility = Visibility.Collapsed;
        WindowHeader.Background = Brushes.Transparent;
        WorkspaceSurface.Margin = new Thickness(0, 10, 10, 10);
        WorkspaceSurface.CornerRadius = new CornerRadius(12);
        NavigationRail.Background = (Brush)FindResource("GlassChromeBrush");
        NavigationRail.BorderBrush = (Brush)FindResource("GlassOutlineBrush");
        NavigationRail.BorderThickness = new Thickness(1);
        NavigationRail.CornerRadius = new CornerRadius(12);
        NavigationRail.Padding = new Thickness(8, 12, 8, 8);
        DetachPreviewRail();
        NavigationDock.LastChildFill = false;
        WorkspaceContent.Margin = new Thickness(24, 51, 24, 12);
        PageTitle.FontSize = 20;
        PageTitle.FontFamily = (FontFamily)FindResource("GlassDisplayFont");
        Resources["Nav"] = FindResource("PreviewNav");
        foreach (var entry in NavigationItems.Children.OfType<RadioButton>())
        {
            entry.Style = (Style)FindResource("PreviewNav");
            if (entry.Content is StackPanel panel) entry.ToolTip = AutomationProperties.GetName(panel);
        }

        var toggle = new Button { Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(0) };
        toggle.Click += (_, _) => { previewRailExpanded = !previewRailExpanded; UpdatePreviewRail(toggle); };
        InstanceRail.Children.Clear();
        InstanceRail.Children.Add(toggle);
        var iconContent = new DockPanel { Margin = new Thickness(7, 0, 7, 0) };
        previewInstanceIcon = new Image
        {
            Width = 32, Height = 32, Stretch = Stretch.UniformToFill,
            Clip = new RectangleGeometry(new Rect(0, 0, 32, 32), 7, 7)
        };
        AutomationProperties.SetName(previewInstanceIcon, "实例图标");
        DockPanel.SetDock(previewInstanceIcon, Dock.Left);
        iconContent.Children.Add(previewInstanceIcon);
        previewInstanceName = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13
        };
        previewInstanceName.SetResourceReference(VisibilityProperty, PreviewExpandedResource);
        iconContent.Children.Add(previewInstanceName);
        previewInstanceIconCard = new Border
        {
            Height = 46, ClipToBounds = true, RenderTransformOrigin = new Point(.5, 1),
            CornerRadius = new CornerRadius(12), Child = iconContent, Visibility = Visibility.Collapsed,
            Background = (Brush)FindResource("GlassChromeBrush")
        };
        Closed += (_, _) => previewInstanceMotion?.Dispose();
        InstanceRail.Children.Add(previewInstanceIconCard);
        UpdatePreviewInstanceLogo();
        UpdatePreviewRail(toggle);
        ApplyInstanceButton.Style = (Style)FindResource("PreviewPrimary");
        ApplyInstanceButton.ClearValue(BackgroundProperty);
        ApplyInstanceButton.ClearValue(MinWidthProperty);
        ApplyInstanceButton.Margin = new Thickness(12, 0, 0, 0);
        WorkspaceHeader.Margin = new Thickness(0, 0, 0, 10);
        PageSubtitle.TextWrapping = TextWrapping.Wrap;
        WorkspaceHeader.Children.Remove(ApplyInstanceButton);
        WorkspaceHeader.Children.Insert(0, ApplyInstanceButton);
        WorkspaceHeader.LastChildFill = true;
        BuildPreviewPages();
        InitializePreviewMaterials();
    }

    private void DetachPreviewRail()
    {
        if (WorkspaceSurface.Child is not Grid workspace || WorkspaceSurface.Parent is not Grid shell) return;
        workspace.Children.Remove(NavigationRail);
        NavigationColumn.Width = new GridLength(0);
        previewRailColumn = new ColumnDefinition { Width = new GridLength(64) };
        shell.ColumnDefinitions.Add(previewRailColumn);
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        shell.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetRow(WorkspaceSurface, 0);
        Grid.SetRowSpan(WorkspaceSurface, 2);
        Grid.SetColumn(WorkspaceSurface, 2);
        Grid.SetColumn(WindowHeader, 2);
        Panel.SetZIndex(WindowHeader, 1);
        WindowHeader.Margin = new Thickness(0, 10, 10, 0);
        Grid.SetRowSpan(NavigationRail, 2);
        NavigationRail.Margin = new Thickness(0, 10, 0, 10);
        shell.Children.Add(NavigationRail);
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(7, 4, 0, 20) };
        brand.Children.Add(new Image
        {
            Source = new BitmapImage(PreviewTheme.LogoUri),
            Width = 30, Height = 30
        });
        var title = new TextBlock
        {
            Text = PreviewTheme.DisplayName, FontSize = 15, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0)
        };
        title.SetResourceReference(VisibilityProperty, PreviewExpandedResource);
        brand.Children.Add(title);
        NavigationItems.Children.Insert(0, brand);
    }

    private void UpdatePreviewRail(Button toggle)
    {
        AnimatePreviewRail(previewRailExpanded ? 168 : 64);
        var labelVisibility = previewRailExpanded ? Visibility.Visible : Visibility.Collapsed;
        Resources[PreviewExpandedResource] = labelVisibility;
        toggle.Content = previewRailExpanded ? "‹  收起导航" : "›";
        toggle.ToolTip = previewRailExpanded ? "收起导航" : "展开导航";
        AutomationProperties.SetName(toggle, toggle.ToolTip.ToString()!);
    }

    private void UpdatePreviewInstanceLogo()
    {
        if (previewInstanceIcon == null || previewInstanceIconCard == null || previewInstanceName == null) return;
        previewInstanceMotion?.Dispose();
        previewInstanceMotion = null;
        var card = previewInstanceIconCard;
        card.RenderTransform = Transform.Identity;
        card.Opacity = 1;
        previewInstanceIcon.Source = null;
        card.Visibility = Visibility.Collapsed;
        if (string.IsNullOrWhiteSpace(instance)) return;
        var path = System.IO.Path.Combine(instance, "PCL", "Logo.png");
        if (!System.IO.File.Exists(path)) return;
        var logo = PCLLF.Wpf.Glass.WallpaperImageDecoder.TryDecode(path, 128);
        if (logo == null) return;
        previewInstanceName.Text = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(instance));
        card.ToolTip = previewInstanceName.Text;
        previewInstanceIcon.Source = logo;
        card.Visibility = Visibility.Visible;
        if (!card.IsVisible || !MotionPreferences.AllowsAnimation) return;
        var scale = new ScaleTransform(.78, .78);
        var lift = new TranslateTransform(0, 10);
        card.RenderTransform = new TransformGroup { Children = new TransformCollection { scale, lift } };
        previewInstanceMotion = new SpringMotion(card, 0, progress =>
        {
            card.Opacity = Math.Clamp(progress, 0, 1);
            scale.ScaleX = scale.ScaleY = .78 + .22 * progress;
            lift.Y = 10 * (1 - progress);
        }, new SpringParameters(.36, .72));
        previewInstanceMotion.Retarget(1);
    }

    private FrameworkElement CreatePreviewNavContent(string tag, string label)
    {
        var glyph = tag switch
        {
            "0" => "\uE80F", "1" => "\uE8B7", "2" => "\uE706",
            "3" => "\uE765", "4" => "\uE90F", "5" => "\uE734", "6" => "\uE713", _ => "•"
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(panel, label);
        ToolTipService.SetToolTip(panel, label);
        panel.Loaded += (_, _) =>
        {
            if (FindLogicalParent<RadioButton>(panel) is not { } button) return;
            AutomationProperties.SetName(button, label);
            button.ToolTip = label;
        };
        panel.Children.Add(new TextBlock
        {
            Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16,
            Width = 28, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });
        var caption = new TextBlock { Text = label, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        caption.SetResourceReference(VisibilityProperty, PreviewExpandedResource);
        panel.Children.Add(caption);
        return panel;
    }
}
