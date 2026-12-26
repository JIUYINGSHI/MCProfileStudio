using Microsoft.Win32;
using PCLLF.Wpf.Glass;
using PCLLF.Wpf.Motion;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace McProfileStudio;

public partial class MainWindow
{
    private GlassWindowBackdrop? previewDesktop;
    private GlassSurface? previewBodyGlass;
    private GlassSurface? previewRailGlass;
    private VideoWallpaperPlayback? previewVideo;
    private SpringMotion? previewPageMotion;
    private SpringMotion? previewRailMotion;
    private Grid? previewActivePage;
    private Grid? previewLeavingPage;
    private int previewPageIndex;

    private void InitializePreviewMaterials()
    {
        AllowsTransparency = true;
        previewBodyGlass = WrapPreviewGlass(WorkspaceSurface, .72);
        previewRailGlass = WrapPreviewGlass(NavigationRail, .48);
        previewRailGlass.PaintsWallpaper = false;
        WindowBackdrop.Background = Brushes.Transparent;
        GlassMaterial.SetFallbackColor(WindowBackdrop, Color.FromRgb(24, 24, 24));
        GlassMaterial.SetWallpaperHost(WindowBackdrop, WindowBackdrop);
        GlassMaterial.SetWallpaperStretch(WindowBackdrop, Stretch.UniformToFill);
        GlassMaterial.SetMinimumBackdropOpacity(WindowBackdrop, .25);
        Loaded += (_, _) => AttachPreviewDesktop();
        SizeChanged += (_, _) => UpdatePreviewFrostViewport();
        StateChanged += (_, _) => previewVideo?.SetPaused(WindowState == WindowState.Minimized);
        Closed += (_, _) =>
        {
            previewPageMotion?.Dispose();
            previewPageMotion = null;
            previewRailMotion?.Dispose();
            previewRailMotion = null;
            previewVideo?.Dispose();
            previewVideo = null;
        };
    }

    private void AttachPreviewDesktop()
    {
        if (previewDesktop != null) return;
        GlassMaterial.SetDesktopBackdropEnabled(this, true);
        previewDesktop = GlassWindowBackdrop.Attach(this, new GlassBackdropOptions
        {
            UseDarkTheme = true,
            EnableExperimentalWin10Backdrop = true,
            DarkFallbackColor = Color.FromRgb(24, 24, 24),
            RegionsForClientSize = PreviewRegions
        });
        previewDesktop.StatusChanged += (_, _) => RefreshPreviewBackdrop();
        RefreshPreviewBackdrop();
    }

    private IReadOnlyList<GlassWindowRegion> PreviewRegions(Size size)
    {
        var rail = previewRailColumn?.Width.Value ?? 64;
        if (size.Width <= rail + 22 || size.Height <= 20) return [];
        return
        [
            new GlassWindowRegion(new Rect(0, 10, rail, size.Height - 20), 12),
            new GlassWindowRegion(new Rect(rail + 12, 10, size.Width - rail - 22, size.Height - 20), 12)
        ];
    }

    private void RefreshPreviewBackdrop()
    {
        if (previewDesktop == null) return;
        GlassMaterial.SetDesktopBackdropEnabled(WindowBackdrop, previewDesktop.HasDesktopBackdrop);
        AppLog.Info($"UI 磨砂：{previewDesktop.Status} / {previewDesktop.Backend} · {previewDesktop.DiagnosticMessage}");
    }

    private static GlassSurface WrapPreviewGlass(Border outer, double opacity)
    {
        var glass = new GlassSurface
        {
            Background = outer.Background,
            BorderBrush = outer.BorderBrush,
            BorderThickness = outer.BorderThickness,
            CornerRadius = outer.CornerRadius,
            Padding = outer.Padding,
            TintOpacity = opacity,
            BlurRadius = 36,
            HighlightOpacity = 0,
            IsBackdropSurface = true
        };
        var content = outer.Child;
        outer.Child = null;
        glass.Child = content;
        outer.Child = glass;
        outer.Background = Brushes.Transparent;
        outer.BorderThickness = new Thickness(0);
        outer.Padding = new Thickness(0);
        return glass;
    }

    private void AnimatePreviewPage(int index)
    {
        var page = index switch
        {
            0 => HomePage, 1 => PacksPage, 2 => ShadersPage, 3 => KeysPage,
            4 => modConfigsPage, 5 => favoriteModsPage, 6 => previewSettingsPage, _ => null
        };
        previewPageMotion?.Dispose();
        previewPageMotion = null;
        if (previewLeavingPage is { } leaving) ResetPage(leaving, ReferenceEquals(leaving, page));
        previewLeavingPage = null;
        var previous = previewActivePage ?? HomePage;
        var direction = index >= previewPageIndex ? 1 : -1;
        previewPageIndex = index;
        previewActivePage = page;
        if (page == null) return;
        ResetPage(page, true);
        if (ReferenceEquals(previous, page) || !MotionPreferences.AllowsAnimation || !page.IsVisible) return;
        previewLeavingPage = previous;
        ResetPage(previous, true);
        previous.IsHitTestVisible = false;
        Panel.SetZIndex(page, 1);
        var enterShift = new TranslateTransform();
        var exitShift = new TranslateTransform();
        var exitScale = new ScaleTransform(1, 1);
        previous.RenderTransformOrigin = new Point(.5, .5);
        previous.RenderTransform = new TransformGroup { Children = new TransformCollection { exitScale, exitShift } };
        page.RenderTransform = enterShift;
        previewPageMotion = new SpringMotion(page, 0, progress =>
        {
            var entry = Math.Clamp((progress - .34) / .66, 0, 1);
            var exit = Math.Clamp(progress / .68, 0, 1);
            var fade = Math.Clamp((progress - .34) / .52, 0, 1);
            page.Opacity = SmoothStep(fade);
            enterShift.Y = direction * 22 * (1 - entry);
            previous.Opacity = 1 - SmoothStep(exit);
            exitShift.Y = -direction * 16 * exit;
            exitScale.ScaleX = exitScale.ScaleY = 1 - .06 * exit;
            if (exit >= 1 && ReferenceEquals(previewLeavingPage, previous))
            {
                ResetPage(previous, false);
                previewLeavingPage = null;
            }
        }, new SpringParameters(.46, .86)) { MaxFrameSeconds = 1 / 40d };
        previewPageMotion.Retarget(1);

        static double SmoothStep(double value) => value * value * (3 - 2 * value);
        static void ResetPage(Grid element, bool visible)
        {
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            element.Opacity = 1;
            element.RenderTransform = Transform.Identity;
            element.IsHitTestVisible = true;
            Panel.SetZIndex(element, 0);
        }
    }

    private void AnimatePreviewRail(double width)
    {
        var column = previewRailColumn ?? NavigationColumn;
        previewRailMotion ??= new SpringMotion(NavigationRail, column.Width.Value, value =>
        {
            column.Width = new GridLength(Math.Max(1, value));
            if (ActualWidth > 0 && ActualHeight > 0)
                previewDesktop?.SetRegions(PreviewRegions(new Size(ActualWidth, ActualHeight)), reserveLeftInset: true);
        }, new SpringParameters(.4, .78)) { MaxFrameSeconds = 1 / 40d };
        previewRailMotion.Retarget(width);
    }

    private void PickPreviewWallpaper(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFileDialog
        {
            Title = "选择工作台壁纸",
            Filter = "图片与视频|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.mp4;*.wmv;*.mov"
        };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var ext = System.IO.Path.GetExtension(picker.FileName).ToLowerInvariant();
            if (ext is ".mp4" or ".wmv" or ".mov")
            {
                var next = new VideoWallpaperPlayback(picker.FileName, Dispatcher, false, (playback, error) =>
                {
                    if (!ReferenceEquals(playback, previewVideo)) return;
                    ResetPreviewWallpaper(sender, args);
                    ShowToast("视频壁纸无法播放", error.Message, false);
                });
                previewVideo?.Dispose();
                previewVideo = next;
                UpdatePreviewFrostViewport();
                SetPreviewWallpaper(next.FrostedSource);
            }
            else
            {
                var image = WallpaperImageDecoder.TryDecode(picker.FileName, 1920) ?? WallpaperImageDecoder.DecodeFallback(picker.FileName, 1920);
                previewVideo?.Dispose();
                previewVideo = null;
                SetPreviewWallpaper(image);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("无法载入 UI 壁纸", ex);
            ShowToast("无法载入壁纸", ex.Message, false);
        }
    }

    private void ResetPreviewWallpaper(object sender, RoutedEventArgs args)
    {
        previewVideo?.Dispose();
        previewVideo = null;
        SetPreviewWallpaper(null);
    }

    private void SetPreviewWallpaper(ImageSource? image)
    {
        GlassMaterial.SetWallpaperSource(WindowBackdrop, image);
        previewDesktop?.SetWallpaperMode(image != null);
        if (previewBodyGlass != null) previewBodyGlass.BlurRadius = previewVideo != null ? 0 : 36;
        if (previewRailGlass != null)
        {
            previewRailGlass.PaintsWallpaper = image != null;
            previewRailGlass.BlurRadius = previewVideo != null ? 0 : 36;
        }
        RefreshPreviewBackdrop();
    }

    private void UpdatePreviewFrostViewport() =>
        previewVideo?.SetFrostViewport(Math.Max(1, ActualWidth), Math.Max(1, ActualHeight), false, 36);
}
