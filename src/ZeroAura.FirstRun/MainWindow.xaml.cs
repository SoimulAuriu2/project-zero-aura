using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ZeroAura.Core.Models;
using ZeroAura.FirstRun.Helpers;
using ZeroAura.FirstRun.ViewModels;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.FirstRun;

public partial class MainWindow : Window
{
    private readonly FirstRunViewModel _vm;
    private readonly AuraSpringAnimator _progressSpring;

    public MainWindow(FirstRunViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        _progressSpring = new AuraSpringAnimator(96.0, w => ProgressFill.Width = Math.Max(0, w), dampingRatio: 1.0, response: 0.32, epsilon: 0.5);

        _vm.ThemeChanged += (themeId, reducedTrans, reducedMotion) =>
        {
            AuraThemeManager.ApplyTheme(Application.Current.Resources, themeId, this, AuraBackdropMode.Solid, reducedTrans, reducedMotion);
        };

        _vm.WallpaperPreviewRequested += (path, transition, origin) =>
        {
            var bmp = WizardAssets.LoadBitmap(path, 1024);
            if (bmp != null) WizWallpaperReveal.TransitionTo(bmp, transition, origin);
        };

        _vm.StepChanged += OnStepChanged;
        _vm.RequestClose += Close;

        Loaded += (_, _) =>
        {
            if (_vm.SelectedWallpaper != null)
            {
                WizWallpaperReveal.SetImageImmediate(WizardAssets.LoadBitmap(_vm.SelectedWallpaper.LaptopPath, 1024));
            }
            UpdateProgressBar(instant: true);
        };
        SizeChanged += (_, _) => UpdateProgressBar(instant: true);
    }

    private void OnStepChanged(int prev, int next)
    {
        UpdateProgressBar(instant: false);
        if (AuraMotion.ShouldReduceMotion)
        {
            StepShift.BeginAnimation(TranslateTransform.XProperty, null);
            StepShift.X = 0;
            StepStage.BeginAnimation(OpacityProperty, new DoubleAnimation(0.5, 1.0, TimeSpan.FromMilliseconds(140)));
            return;
        }

        double fromX = next >= prev ? 20.0 : -20.0;
        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        StepStage.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        StepShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(fromX, 0.0, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
    }

    private void UpdateProgressBar(bool instant)
    {
        double targetWidth = ActualWidth > 0 ? ActualWidth * _vm.StepFraction : 96.0;
        if (instant || AuraMotion.ShouldReduceMotion) _progressSpring.SnapTo(targetWidth);
        else _progressSpring.SetTarget(targetWidth);
    }

    private void WizTheme_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WizardThemeChoice choice) _vm.SelectTheme(choice);
    }

    private void WizAccent_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WizardAccentChoice choice) _vm.SelectAccent(choice);
    }

    private void WizWall_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WizardWallpaperChoice choice)
        {
            var pt = fe.ActualWidth > 0 && fe.ActualHeight > 0 ? e.GetPosition(fe) : new Point(0.5, 0.5);
            var norm = fe.ActualWidth > 0 && fe.ActualHeight > 0
                ? new Point(pt.X / fe.ActualWidth, pt.Y / fe.ActualHeight)
                : new Point(0.5, 0.5);
            _vm.SelectWallpaper(choice, norm);
        }
    }

    private void RoundedPreview_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
        {
            fe.Clip = new RectangleGeometry(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight), 12, 12);
        }
    }

    private void RoundedThumb_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
        {
            fe.Clip = new RectangleGeometry(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight), 6, 6);
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    public async void RunDemoCaptureAsync(string outDir)
    {
        try
        {
            Directory.CreateDirectory(outDir);
            Width = 960;
            Height = 640;
            WindowState = WindowState.Normal;
            await WaitUiAsync(250);

            _vm.CurrentStep = 0;
            await WaitUiAsync(200);
            SaveCapture(Path.Combine(outDir, "wizard-0-welcome.png"));

            _vm.CurrentStep = 2;
            await WaitUiAsync(240);
            SaveCapture(Path.Combine(outDir, "wizard-2-theme.png"));

            _vm.IconMode = AuraIconMode.ZeroAura;
            _vm.CurrentStep = 4;
            await WaitUiAsync(240);
            SaveCapture(Path.Combine(outDir, "wizard-4-icons.png"));

            _vm.IconMode = AuraIconMode.WindowsDefault;
            await WaitUiAsync(220);
            SaveCapture(Path.Combine(outDir, "wizard-4-icons-windows.png"));
            _vm.IconMode = AuraIconMode.ZeroAura;

            _vm.CurrentStep = 5;
            await WaitUiAsync(240);
            SaveCapture(Path.Combine(outDir, "wizard-5-wallpaper.png"));

            _vm.CurrentStep = 6;
            await WaitUiAsync(240);
            SaveCapture(Path.Combine(outDir, "wizard-6-desktop.png"));

            _vm.CurrentStep = 8;
            await WaitUiAsync(240);
            SaveCapture(Path.Combine(outDir, "wizard-8-review.png"));
        }
        finally
        {
            Close();
        }
    }

    private async Task WaitUiAsync(int ms)
    {
        await Task.Delay(ms);
        await Dispatcher.InvokeAsync(() => UpdateLayout(), DispatcherPriority.Render);
    }

    private void SaveCapture(string path)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        int pxW = Math.Max(1, (int)Math.Round(ActualWidth * dpi.DpiScaleX));
        int pxH = Math.Max(1, (int)Math.Round(ActualHeight * dpi.DpiScaleY));
        var rtb = new RenderTargetBitmap(pxW, pxH, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        rtb.Render(RootBorder);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        enc.Save(fs);
    }
}
