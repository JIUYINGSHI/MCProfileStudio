using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace McProfileStudio;

internal static class PreviewTheme
{
    internal const string DisplayName = "方序";
    internal static readonly Uri LogoUri = new("pack://application:,,,/Assets/fangxu.png");
    internal static bool Enabled =>
#if UI_PREVIEW
        true;
#else
        false;
#endif

    internal static Brush Brush(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;
    internal static Brush DangerFill { get; } = Brush(Enabled ? "#493337" : "#703038");

    internal static void MarkDestructive(Button button)
    {
        button.Background = DangerFill;
        if (Enabled) button.SetResourceReference(Control.ForegroundProperty, "PreviewDangerText");
    }

    internal static void Apply(ResourceDictionary resources)
    {
        var upstream = new ResourceDictionary
        {
            Source = new Uri("ThirdParty/PclLiving/WorkbenchResources.xaml", UriKind.Relative)
        };
        resources.MergedDictionaries.Add(upstream);
        resources["AppFont"] = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI, Segoe UI");
        foreach (var (local, original) in new[]
        {
            ("GlassBrush", "GlassMainBrush"), ("PanelBrush", "GlassCardBrush"),
            ("GlassLineBrush", "GlassOutlineBrush"), ("MutedTextBrush", "GlassSecondaryTextBrush"),
            ("AccentBrush", "GlassAccentBrush"), ("PanelHoverBrush", "GlassHoverBrush"),
            ("ControlInputBrush", "GlassControlBrush"), ("ControlPopupBrush", "GlassFloatingBrush"),
            ("ControlFocusBrush", "GlassAccentBrush"), ("ControlSelectionBrush", "GlassSelectedBrush")
        })
            resources[local] = upstream[original];
        var controls = new ResourceDictionary { Source = new Uri("PreviewTheme.xaml", UriKind.Relative) };
        resources.MergedDictionaries.Add(controls);
        foreach (var key in controls.Keys)
            resources[key] = controls[key];
        var presentation = new ResourceDictionary { Source = new Uri("ThirdParty/PclLiving/PresentationResources.xaml", UriKind.Relative) };
        resources.MergedDictionaries.Add(presentation);
        Style Compact(Type type, Style basis)
        {
            var style = new Style(type, basis);
            style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 32d));
            if (type == typeof(Button)) style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 5, 12, 5)));
            return style;
        }
        resources[typeof(Button)] = Compact(typeof(Button), (Style)upstream["GlassButton"]);
        resources[typeof(System.Windows.Controls.CheckBox)] = upstream["GlassCheckBox"];
        var combo = Compact(typeof(ComboBox), (Style)presentation["GlassPresentationComboBox"]);
        combo.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("PreviewComboFace")));
        resources[typeof(ComboBox)] = combo;
        resources[typeof(ComboBoxItem)] = presentation["GlassPresentationComboItem"];
        resources[typeof(TextBox)] = Compact(typeof(TextBox), (Style)presentation["GlassPresentationTextBox"]);
        resources[typeof(System.Windows.Controls.Expander)] = presentation["GlassPresentationExpander"];
        resources[typeof(ListBoxItem)] = controls["PreviewInventoryItem"];
        resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = presentation["GlassPresentationScrollBar"];
        resources["PreviewPrimary"] = Compact(typeof(Button), (Style)upstream["GlassLaunchButton"]);
        resources["PreviewDangerText"] = Brush("#FFE8E8");
        resources["DangerButtonBrush"] = DangerFill;
        resources["TabStripBrush"] = upstream["GlassControlBrush"];
        resources["TabSelectionBrush"] = upstream["GlassSelectedBrush"];

        foreach (var (key, color) in new[]
        {
            ("Text", "#FFF4F4F4"), ("Secondary", "#FFD6D6D6"), ("Fill", "#B0202020"),
            ("Field", "#660A0A0A"), ("FieldFocused", "#7A0A0A0A"), ("Hover", "#2AFFFFFF"),
            ("Selected", "#3AFFFFFF"), ("Edge", "#20FFFFFF"), ("InputEdge", "#20FFFFFF"),
            ("FocusEdge", "#8CFFFFFF"), ("ControlStroke", "#20FFFFFF"),
            ("Accent", "#FFE6E6E6"), ("Popup", "#FF202020"), ("Track", "#38FFFFFF")
        })
            resources["GlassPresentation" + key] = Brush(color);
    }
}
