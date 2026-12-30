using System.Windows;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ZeroAura.Core.Models;
using ZeroAura.Personalization.Helpers;
using ZeroAura.Personalization.ViewModels;
using ZeroAura.UI.Shared.Controls;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Personalization;

public partial class MainWindow : Window
{
    private readonly PersonalizationViewModel _vm;
    private readonly AuraSpringAnimator _navPillSpring;
    private readonly DispatcherTimer _toastTimer;
    private readonly bool _isDemoCapture;
    private Point _lastClickOrigin = new(0.5, 0.5);
    private int _prevNavIndex;
    private readonly Dictionary<AuraDesktopWidgetWindow.WidgetKind, AuraDesktopWidgetWindow> _widgets = new();
    private AuraFloatingDockWindow? _floatingDock;
    private readonly Dictionary<string, AuraFloatingDockWindow> _secondaryDocks = new();
    private IEnumerable<AuraFloatingDockWindow> AllDocks => (_floatingDock == null ? Enumerable.Empty<AuraFloatingDockWindow>() : new[] { _floatingDock }).Concat(_secondaryDocks.Values).ToList();
    private AuraStartMenuWindow? _startMenu;
    internal Action<bool, string>? StartMenuReport { get; set; }
    private AuraSystemTrayHost? _trayHost;
    private WindowsKeyHook? _winKeyHook;
    private bool _backgroundInitialized;
    private TimeSpan _prewarmDelay;
    private bool _explicitQuit;

    public MainWindow(PersonalizationViewModel vm, bool isDemoCapture = false)
    {
        InitializeComponent();
        _vm = vm;
        _isDemoCapture = isDemoCapture;
        DataContext = vm;

        AssetLocator.BindWindowIcon(this);

        // Apple-design critically damped spring driving BOTH the soft pill AND top-layer blue bar
        _navPillSpring = new AuraSpringAnimator(0.0, y =>
        {
            NavActivePillShift.Y = y;
            NavActiveBarShift.Y = y;
        }, dampingRatio: 1.0, response: 0.28, epsilon: 0.1);

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.6) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            HideToast();
        };

        _vm.ThemeVisualSwapRequested += OnThemeVisualSwapRequested;
        _vm.PreviewWallpaperRequested += OnPreviewWallpaperRequested;
        _vm.ReplayWallpaperRequested += OnReplayWallpaperRequested;
        _vm.DesktopWallpaperTransitionRequested += OnDesktopWallpaperTransitionRequested;
        _vm.ToastRequested += OnToastRequested;
        _vm.FontFamilyChanged += OnFontFamilyChanged;
        _vm.WidgetsChanged += SyncDesktopWidgets;
        _vm.LiveWallpaperChanged += SyncLiveWallpaper;
        _vm.FloatingDockChanged += SyncFloatingDock;
        _vm.CustomStartMenuChanged += OnCustomStartMenuChanged;
        _vm.StartMenuConfigChanged += OnStartMenuConfigChanged;
        _vm.AutoPauseInGamesChanged += OnAutoPauseInGamesChanged;
        _vm.PinnedDockAppsChanged += apps =>
        {
            foreach (var dock in AllDocks) dock.UpdatePinnedApps(apps);
            _startMenu?.UpdatePinnedApps(apps);
        };
        _vm.LiveAccentPreviewRequested += OnLiveAccentPreview;
        DesktopOcclusionMonitor.Shared.VisibilityStatusChanged += _ => Dispatcher.BeginInvoke(new Action(() => _vm.NotifyWidgetVisibilityChanged()));
        AppDomain.CurrentDomain.ProcessExit += OnProcessExitSafety;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        IsVisibleChanged += (_, _) =>
        {
            foreach (var dock in AllDocks) dock.RefreshSoon();
            if (IsVisible) RedrawTextBoxes(this);
            // The monitor hears nothing about this app's own windows.
            DesktopOcclusionMonitor.Shared.NotifyLayoutChanged();
        };
        LocationChanged += (_, _) => { foreach (var dock in AllDocks) dock.CheckCoveredSoon(); };
        SizeChanged += (_, _) => { foreach (var dock in AllDocks) dock.CheckCoveredSoon(); };
        Activated += (_, _) => { foreach (var dock in AllDocks) dock.RefreshSoon(); };
        _vm.QuitForUpdateRequested += RequestExplicitQuit;
        StateChanged += (_, _) => DesktopOcclusionMonitor.Shared.NotifyLayoutChanged();

        Loaded += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_vm.SelectedFontFamily))
            {
                FontFamily = new FontFamily(_vm.SelectedFontFamily);
            }
            var initialBmp = AssetLocator.LoadBitmap(_vm.CurrentHeroWallpaperPath, 1280);
            OverviewWallpaperReveal.SetImageImmediate(initialBmp);
            WallpaperPageReveal.SetImageImmediate(initialBmp);
            _prevNavIndex = _vm.SelectedNavIndex;
            UpdateNavPillPosition(_vm.SelectedNavIndex, instant: true);
            InitializeBackgroundShell();
        };

        // Drawn on the CPU, like the Dock and its previews: drawn by the graphics card, this window has come up empty.
        SourceInitialized += (_, _) =>
        {
            if (System.Windows.PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource { CompositionTarget: { } target })
                target.RenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        };

        Closing += (_, e) =>
        {
            if (!_explicitQuit && !_isDemoCapture && _vm.KeepRunningInTray && (_vm.FloatingDockEnabled || _vm.WidgetsEnabled || _vm.CustomStartMenuEnabled || _vm.HasLiveWallpaper))
            {
                e.Cancel = true;
                EnsureTrayHost();
                Hide();
                TrimMemoryForTray();
                _trayHost?.ShowMinimizedBalloonOnce();
            }
        };

        Closed += (_, _) =>
        {
            AppDomain.CurrentDomain.ProcessExit -= OnProcessExitSafety;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            DisposeWindowsKeyHook();
            _trayHost?.Dispose();
            _trayHost = null;
            CloseStartMenu();
            CloseAllWidgets();
            _liveWallpaper?.Dispose();
            CloseFloatingDock();
            ZeroAura.ThemeEngine.Platform.WindowsShellNotifier.RestoreNativeTaskbarIfHidden();
            if (!_isDemoCapture && Application.Current != null)
            {
                Application.Current.Shutdown(0);
            }
        };
    }

    public void InitializeBackgroundShell(TimeSpan prewarmDelay = default)
    {
        _prewarmDelay = prewarmDelay;
        if (!_isDemoCapture)
        {
            EnsureTrayHost();
        }
        if (_backgroundInitialized) return;
        _backgroundInitialized = true;
        DesktopOcclusionMonitor.Shared.AutoPauseInGames = _vm.AutoPauseInGames;
        if (_vm.WidgetsEnabled)
        {
            SyncDesktopWidgets(_vm.WidgetConfig);
        }
        if (_vm.FloatingDockEnabled)
        {
            SyncFloatingDock(true, _vm.AutoHideNativeTaskbar);
        }
        SyncWindowsKeyHook();
        SyncLiveWallpaper();
    }

    private ZeroAura.UI.Shared.Controls.LiveWallpaper? _liveWallpaper;
    private string _liveWallpaperShown = string.Empty;

    private void SyncLiveWallpaper()
    {
        if (_isDemoCapture || !_backgroundInitialized) return;
        string path = _vm.LiveWallpaperPath;
        if (_liveWallpaper != null && path == _liveWallpaperShown)
        {
            _liveWallpaper.PluggedOnly = _vm.LiveWallpaperPluggedOnly;
            return;
        }
        _liveWallpaper?.Dispose();
        _liveWallpaper = null;
        _liveWallpaperShown = path;
        // A missing file (a drive not plugged in yet) stays chosen and plays the next time.
        if (!System.IO.File.Exists(path)) return;
        _liveWallpaper = new ZeroAura.UI.Shared.Controls.LiveWallpaper(path, _vm.LiveWallpaperPluggedOnly);
        _liveWallpaper.Failed += why => Dispatcher.BeginInvoke(new Action(() => _vm.ReportLiveWallpaperFailure(why)));
        _liveWallpaper.Start();
    }

    private void EnsureTrayHost()
    {
        if (_trayHost != null) return;
        _trayHost = new AuraSystemTrayHost(
            onOpen: () => Dispatcher.BeginInvoke(new Action(RestoreFromTray)),
            onToggleLightDark: () => Dispatcher.BeginInvoke(new Action(() => _vm.QuickToggleLightDarkCommand.Execute(null))),
            onToggleDock: () => Dispatcher.BeginInvoke(new Action(() => _vm.FloatingDockEnabled = !_vm.FloatingDockEnabled)),
            onToggleWidgets: () => Dispatcher.BeginInvoke(new Action(() => _vm.WidgetsEnabled = !_vm.WidgetsEnabled)),
            onQuit: () => Dispatcher.BeginInvoke(new Action(RequestExplicitQuit)),
            onToggleStartMenu: () => Dispatcher.BeginInvoke(new Action(() => _vm.CustomStartMenuEnabled = !_vm.CustomStartMenuEnabled)),
            isDockOn: () => _vm.FloatingDockEnabled,
            isWidgetsOn: () => _vm.WidgetsEnabled,
            isStartMenuOn: () => _vm.CustomStartMenuEnabled);
    }

    private void TrimMemoryForTray()
    {
        try
        {
            OverviewWallpaperReveal.SetImageImmediate(null);
            WallpaperPageReveal.SetImageImmediate(null);
            _vm.ReleaseCachedPreviews();
            _startMenu?.ReleaseCachedIcons();
            NativeStockIconExtractor.ClearDynamicIconCache();
            GC.Collect(2, GCCollectionMode.Optimized);
            GC.WaitForPendingFinalizers();
            DesktopOcclusionMonitor.TrimWorkingSet();
        }
        catch { }
    }

    public void RestoreFromTray()
    {
        if (!IsVisible)
        {
            _vm.EnsureListsLoaded();
            var bmp = AssetLocator.LoadBitmap(_vm.CurrentHeroWallpaperPath, 1280);
            OverviewWallpaperReveal.SetImageImmediate(bmp);
            WallpaperPageReveal.SetImageImmediate(bmp);
            _vm.EnsureActiveTabResourcesLoaded();
            Show();
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    public void RequestExplicitQuit()
    {
        _explicitQuit = true;
        Close();
    }

    private void OnAutoPauseInGamesChanged(bool enabled)
    {
        DesktopOcclusionMonitor.Shared.AutoPauseInGames = enabled;
        DesktopOcclusionMonitor.Shared.NotifyLayoutChanged();
        foreach (var dock in AllDocks) dock.AutoPauseInGames = enabled;
    }

    private void QuitApp_Click(object sender, RoutedEventArgs e) => RequestExplicitQuit();

    private void OpacityBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb) return;
        if (e.Key == Key.Enter)
        {
            _vm.WidgetOpacityPercentText = tb.Text;
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            int step = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? 5 : 1;
            _vm.NudgeWidgetOpacity(step);
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            int step = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? -5 : -1;
            _vm.NudgeWidgetOpacity(step);
            e.Handled = true;
        }
    }

    private static void OnProcessExitSafety(object? sender, EventArgs e)
    {
        ZeroAura.ThemeEngine.Platform.WindowsShellNotifier.RestoreNativeTaskbarIfHidden();
    }

    internal void OnLiveAccentPreview(string hex)
    {
        try
        {
            if (!ZeroAura.Core.Design.AuraIconTintEngine.TryParseTintHex(hex, out _, out _, out byte r, out byte g, out byte b)) return;
            var c = Color.FromRgb(r, g, b);
            var soft = Color.FromArgb(44, r, g, b);
            var hover = Color.FromRgb((byte)Math.Min(255, r + 18), (byte)Math.Min(255, g + 18), (byte)Math.Min(255, b + 18));
            Application.Current.Resources["AuraAccentColor"] = c;
            Application.Current.Resources["AuraAccentBrush"] = new SolidColorBrush(c);
            Application.Current.Resources["AuraAccentHoverBrush"] = new SolidColorBrush(hover);
            Application.Current.Resources["AuraAccentSoftBrush"] = new SolidColorBrush(soft);
            foreach (var kv in _widgets)
            {
                double? ov = _vm.WidgetConfig.WidgetOpacities != null && _vm.WidgetConfig.WidgetOpacities.TryGetValue(kv.Key.ToString(), out double v) ? v : (double?)null;
                kv.Value.ApplyThemeStyle(_vm.SelectedFontFamily, _vm.WidgetConfig.Opacity, _vm.ReducedTransparency, opacityOverride: ov, hasOverrideArg: true);
            }
            foreach (var dock in AllDocks) dock.ApplyThemeStyle(_vm.ReducedTransparency);
        }
        catch { }
    }

    private StartMenuAppearanceOptions BuildStartMenuOptions() => new()
    {
        Layout = _vm.StartMenuLayout,
        GlassOpacity = _vm.StartMenuOpacity,
        ShowQuickFolders = _vm.StartMenuShowQuickFolders,
        ShowAllApps = _vm.StartMenuShowAllApps,
        WeatherCity = _vm.WidgetConfig.WeatherCity ?? string.Empty
    };

    private void OnCustomStartMenuChanged(bool enabled)
    {
        foreach (var dock in AllDocks) dock.SetCustomStartAction(StartActionFor(dock));
        if (!enabled) CloseStartMenu();
        SyncWindowsKeyHook();
    }

    private void OnStartMenuConfigChanged()
    {
        _startMenu?.ApplyThemeStyle(_vm.ReducedTransparency, _vm.SelectedFontFamily, BuildStartMenuOptions());
        SyncWindowsKeyHook();
    }

    private void SyncWindowsKeyHook()
    {
        bool shouldHook = !_isDemoCapture && _vm.CustomStartMenuEnabled && _vm.StartMenuHookWinKey;
        if (shouldHook)
        {
            if (_winKeyHook == null)
            {
                _winKeyHook = new WindowsKeyHook(
                    onWinKeyTap: () => Dispatcher.BeginInvoke(new Action(() => ToggleCustomStartMenu()), DispatcherPriority.Send),
                    shouldSkip: () => _vm.AutoPauseInGames && DesktopOcclusionMonitor.IsFullscreenAppOrGameActive(),
                    onWinKeyDown: () => Dispatcher.BeginInvoke(new Action(() => _startMenu?.PrepareToOpen(StartMenuAnchor())), DispatcherPriority.Send));
            }
            EnsureStartMenuPrewarmed();
        }
        else
        {
            DisposeWindowsKeyHook();
        }
    }

    private void EnsureStartMenuPrewarmed()
    {
        if (_isDemoCapture) return;
        if (_prewarmDelay > TimeSpan.Zero)
        {
            // Signing in is busy enough. Opening the menu sooner still loads it right away.
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = _prewarmDelay };
            _prewarmDelay = TimeSpan.Zero;
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (_vm.CustomStartMenuEnabled) EnsureStartMenuPrewarmed();
            };
            timer.Start();
            return;
        }
        if (_startMenu == null)
        {
            _startMenu = CreateStartMenuWindow();
        }
        _startMenu.PrewarmCatalogAsync();
    }

    private AuraStartMenuWindow CreateStartMenuWindow()
    {
        var sm = new AuraStartMenuWindow(
            _vm.PinnedDockApps.ToList(),
            _vm.ReducedTransparency,
            onPinnedAppsChanged: apps => Dispatcher.BeginInvoke(new Action(() => _vm.UpdatePinnedDockAppsFromDock(apps))),
            options: BuildStartMenuOptions(),
            onOpenPersonalization: () => Dispatcher.BeginInvoke(new Action(() =>
            {
                RestoreFromTray();
                NavigateTo(6, fromKeyboard: false);
            })));
        sm.ApplyThemeStyle(_vm.ReducedTransparency, _vm.SelectedFontFamily, BuildStartMenuOptions());
        sm.Report = (wrong, line) => StartMenuReport?.Invoke(wrong, line);
        // Alt+F4 closes it for good; the next press needs a new one.
        sm.Closed += (_, _) => { if (ReferenceEquals(_startMenu, sm)) _startMenu = null; };
        sm.IsVisibleChanged += (_, _) => { foreach (var dock in AllDocks) dock.HoldOpen = sm.IsVisible && !sm.IsWarmingUp; };
        return sm;
    }

    private void DisposeWindowsKeyHook()
    {
        if (_winKeyHook != null)
        {
            _winKeyHook.Dispose();
            _winKeyHook = null;
        }
    }

    private void PreviewStartMenu_Click(object sender, RoutedEventArgs e)
    {
        ToggleCustomStartMenu(DateTime.UtcNow);
    }

    private void OnDockStartClick(AuraFloatingDockWindow? dock) => ToggleCustomStartMenu(dock?.StartPressedUtc, ReferenceEquals(dock, _floatingDock) ? null : dock?.Screen);

    private void ToggleCustomStartMenu(DateTime? pressedUtc = null, ScreenAreas.Area? secondaryScreen = null)
    {
        if (_startMenu == null)
        {
            _startMenu = CreateStartMenuWindow();
        }
        else if (!_startMenu.IsVisible || _startMenu.IsWarmingUp) // restyling a moving menu would make it stutter
        {
            _startMenu.ApplyThemeStyle(_vm.ReducedTransparency, _vm.SelectedFontFamily, BuildStartMenuOptions());
        }

        if (secondaryScreen != null)
        {
            _startMenu.ToggleNearBottomCenter(
                _vm.AutoHideNativeTaskbar ? secondaryScreen.Bounds.Bottom - 78.0 : secondaryScreen.Work.Bottom - 74.0,
                pressedUtc, secondaryScreen.Work);
            return;
        }

        _startMenu.ToggleNearBottomCenter(StartMenuAnchor(), pressedUtc);
    }

    private double StartMenuAnchor() => (_vm.FloatingDockEnabled && _vm.AutoHideNativeTaskbar)
        ? SystemParameters.PrimaryScreenHeight - 78.0
        : (_vm.FloatingDockEnabled
            ? SystemParameters.WorkArea.Bottom - 74.0
            : SystemParameters.WorkArea.Bottom - 10.0);

    private void CloseStartMenu()
    {
        if (_startMenu != null)
        {
            try { _startMenu.Close(); } catch { }
            _startMenu = null;
        }
    }

    private void SyncFloatingDock(bool enabled, bool hideNativeTaskbar)
    {
        var shell = new ZeroAura.ThemeEngine.Platform.WindowsShellNotifier();
        if (!enabled)
        {
            CloseFloatingDock();
            shell.SetNativeTaskbarVisible(true);
            return;
        }

        if (hideNativeTaskbar) shell.SetNativeTaskbarVisible(false);
        else shell.SetNativeTaskbarVisible(true);

        if (_floatingDock == null)
        {
            _floatingDock = CreateDock(hideNativeTaskbar, null);
            _floatingDock.Show();
            HwndSource.FromHwnd(new WindowInteropHelper(_floatingDock).Handle)?.AddHook(OnDockMessage);
        }
        else
        {
            UpdateDock(_floatingDock, hideNativeTaskbar);
        }
        SyncSecondaryDocks();
    }

    private static readonly int TaskbarCreated = RegisterWindowMessageW("TaskbarCreated");

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessageW(string name);

    /// <summary>Explorer restarted (changing icons does that): its new taskbar knows nothing of the dock.</summary>
    private IntPtr OnDockMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == TaskbarCreated)
        {
            HideNewTaskbar();
            // Explorer is still loading its settings and may put auto-hide back.
            var again = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            again.Tick += (_, _) => { again.Stop(); HideNewTaskbar(); };
            again.Start();
        }
        return IntPtr.Zero;
    }

    private void HideNewTaskbar()
    {
        if (_floatingDock != null && _vm.FloatingDockEnabled && _vm.AutoHideNativeTaskbar)
            new ZeroAura.ThemeEngine.Platform.WindowsShellNotifier().SetNativeTaskbarVisible(false);
    }

    private AuraFloatingDockWindow CreateDock(bool hideNativeTaskbar, string? secondaryMonitor)
    {
        AuraFloatingDockWindow? dock = null;
        dock = new AuraFloatingDockWindow(
            _vm.PinnedDockApps.ToList(),
            hideNativeTaskbar,
            onOpenPersonalization: () => Dispatcher.BeginInvoke(new Action(() =>
            {
                RestoreFromTray();
                NavigateTo(6, fromKeyboard: false);
            })),
            onPinnedAppsChanged: apps => Dispatcher.BeginInvoke(new Action(() =>
            {
                _vm.UpdatePinnedDockAppsFromDock(apps);
                foreach (var other in AllDocks) if (!ReferenceEquals(other, dock)) other.UpdatePinnedApps(apps);
            })),
            reducedTransparency: _vm.ReducedTransparency,
            onRequestQuit: () => Dispatcher.BeginInvoke(new Action(RequestExplicitQuit)),
            autoPauseInGames: _vm.AutoPauseInGames,
            secondaryMonitor: secondaryMonitor,
            onOpenApp: () => Dispatcher.BeginInvoke(new Action(RestoreFromTray)))
        {
            HideWhenCovered = _vm.DockHideWhenCovered
        };
        dock.SetCustomStartAction(StartActionFor(dock));
        return dock;
    }

    private Action? StartActionFor(AuraFloatingDockWindow dock) => _vm.CustomStartMenuEnabled
        ? () => Dispatcher.BeginInvoke(new Action(() => OnDockStartClick(dock)))
        : null;

    private void UpdateDock(AuraFloatingDockWindow dock, bool hideNativeTaskbar)
    {
        dock.SetCustomStartAction(StartActionFor(dock));
        dock.HideWhenCovered = _vm.DockHideWhenCovered;
        dock.UpdatePinnedApps(_vm.PinnedDockApps.ToList());
        dock.ApplyThemeStyle(_vm.ReducedTransparency, hideNativeTaskbar);
    }

    /// <summary>One dock per extra monitor, matching whatever is plugged in now.</summary>
    private void SyncSecondaryDocks()
    {
        var monitors = _floatingDock == null
            ? new List<string>()
            : ScreenAreas.GetAll().Where(a => !a.IsPrimary).Select(a => a.Device).ToList();
        foreach (string gone in _secondaryDocks.Keys.Except(monitors).ToList())
        {
            try { _secondaryDocks[gone].Close(); } catch { }
            _secondaryDocks.Remove(gone);
        }
        foreach (string monitor in monitors)
        {
            if (_secondaryDocks.TryGetValue(monitor, out var dock)) UpdateDock(dock, _vm.AutoHideNativeTaskbar);
            else
            {
                _secondaryDocks[monitor] = dock = CreateDock(_vm.AutoHideNativeTaskbar, monitor);
                dock.Show();
            }
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(SyncSecondaryDocks), DispatcherPriority.Background);

    private void CloseFloatingDock()
    {
        foreach (var dock in _secondaryDocks.Values.ToList())
        {
            try { dock.Close(); } catch { }
        }
        _secondaryDocks.Clear();
        if (_floatingDock != null)
        {
            try { _floatingDock.Close(); } catch { }
            _floatingDock = null;
        }
    }

    private void OnThemeVisualSwapRequested(string themeId, bool reducedTransparency, bool reducedMotion)
    {
        AuraThemeManager.ApplyTheme(Application.Current.Resources, themeId, this, _vm.SelectedBackdropMode, reducedTransparency, reducedMotion);
        foreach (var kv in _widgets)
        {
            double? ov = _vm.WidgetConfig.WidgetOpacities != null && _vm.WidgetConfig.WidgetOpacities.TryGetValue(kv.Key.ToString(), out double v) ? v : (double?)null;
            kv.Value.ApplyThemeStyle(_vm.SelectedFontFamily, _vm.WidgetConfig.Opacity, reducedTransparency, opacityOverride: ov, hasOverrideArg: true);
        }
        foreach (var dock in AllDocks) dock.ApplyThemeStyle(reducedTransparency);
        _startMenu?.ApplyThemeStyle(reducedTransparency, _vm.SelectedFontFamily, BuildStartMenuOptions());
        RedrawTextBoxes(this);
    }

    /// <summary>
    /// A WPF text box keeps its drawn lines, and can go on showing the old theme's text color after a switch
    /// (dark text on dark). Setting its style again makes it draw from scratch.
    /// </summary>
    private static void RedrawTextBoxes(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBox { Style: { } style } box)
            {
                box.Style = null;
                box.Style = style;
            }
            else if (child is DependencyObject d) RedrawTextBoxes(d);
        }
    }

    private void OnFontFamilyChanged(string family)
    {
        if (!string.IsNullOrWhiteSpace(family))
        {
            FontFamily = new FontFamily(family);
        }
    }

    private void SyncDesktopWidgets(AuraWidgetConfig cfg)
    {
        if (!cfg.Enabled)
        {
            CloseAllWidgets();
            _vm.NotifyWidgetVisibilityChanged();
            return;
        }

        // Widgets that are only now appearing make room for the ones already there.
        AuraDesktopWidgetWindow.SeparateFaces(cfg, k => !_widgets.ContainsKey(k));
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.AnalogClock, cfg.ShowAnalogClock, cfg);
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.DigitalClock, cfg.ShowClock, cfg);
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.SystemStats, cfg.ShowSystemStats, cfg);
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.Calendar, cfg.ShowCalendar, cfg);
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.Battery, cfg.ShowBattery, cfg);
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.FocusTimer, cfg.ShowFocusTimer, cfg);
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.QuickNotes, cfg.ShowNotes, cfg);
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.MediaPlayer, cfg.ShowMediaPlayer, cfg);
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.Weather, cfg.ShowWeather, cfg);
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.Storage, cfg.ShowStorage, cfg);
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.Network, cfg.ShowNetwork, cfg);
        SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind.Progress, cfg.ShowProgress, cfg);
        for (var kind = AuraDesktopWidgetWindow.WidgetKind.Tasks; kind <= AuraDesktopWidgetWindow.WidgetKind.Breathe; kind++) SyncSingleWidget(kind, cfg.IsShown(kind.ToString()), cfg);
        _vm.NotifyWidgetVisibilityChanged();
    }

    private void SyncSingleWidget(AuraDesktopWidgetWindow.WidgetKind kind, bool enabled, AuraWidgetConfig cfg)
    {
        if (!enabled)
        {
            if (_widgets.TryGetValue(kind, out var existing))
            {
                try { existing.Close(); } catch { }
                _widgets.Remove(kind);
            }
            return;
        }

        if (!_widgets.TryGetValue(kind, out var w))
        {
            w = new AuraDesktopWidgetWindow(
                kind,
                cfg,
                (x, y) => _vm.UpdateWidgetPosition(kind, x, y),
                _vm.ReducedTransparency,
                onAddMoreWidgets: () => Dispatcher.BeginInvoke(new Action(() =>
                {
                    RestoreFromTray();
                    NavigateTo(6, fromKeyboard: false);
                })),
                onRemoveWidget: k => Dispatcher.BeginInvoke(new Action(() => _vm.RemoveWidgetKind(k))),
                onResetPositions: () => Dispatcher.BeginInvoke(new Action(() => _vm.ResetWidgetPositionsPublic())),
                onWeatherCityChanged: c => Dispatcher.BeginInvoke(new Action(() => _vm.UpdateWeatherCity(c))),
                onOpacityOverrideChanged: (k, ov) => Dispatcher.BeginInvoke(new Action(() => _vm.UpdateWidgetOpacityOverride(k, ov))),
                onScaleChanged: (k, s) => _vm.UpdateWidgetScale(k, s),
                onLockChanged: (k, locked, all) => Dispatcher.BeginInvoke(new Action(() => _vm.UpdateWidgetLock(k, locked, all))));
            _widgets[kind] = w;
            w.Show();
        }
        else
        {
            w.ApplyLayout(cfg);
            double? ov = cfg.WidgetOpacities != null && cfg.WidgetOpacities.TryGetValue(kind.ToString(), out double v) ? v : (double?)null;
            w.ApplyThemeStyle(cfg.FontFamily, cfg.Opacity, _vm.ReducedTransparency, cfg.WeatherCity, opacityOverride: ov, hasOverrideArg: true);
        }
    }

    private void CloseAllWidgets()
    {
        foreach (var w in _widgets.Values.ToList())
        {
            try { w.Close(); } catch { }
        }
        _widgets.Clear();
    }

    private void OnPreviewWallpaperRequested(string wallpaperPath, AuraWallpaperTransition transition, Point normalizedOrigin)
    {
        var bmp = AssetLocator.LoadBitmap(wallpaperPath, 1280);
        if (bmp == null) return;
        OverviewWallpaperReveal.TransitionTo(bmp, transition, normalizedOrigin);
        WallpaperPageReveal.TransitionTo(bmp, transition, normalizedOrigin);
    }

    private void OnReplayWallpaperRequested(string underPath, string overPath, AuraWallpaperTransition transition, Point normalizedOrigin)
    {
        var underBmp = AssetLocator.LoadBitmap(underPath, 1280);
        var overBmp = AssetLocator.LoadBitmap(overPath, 1280);
        if (underBmp == null || overBmp == null)
        {
            OnPreviewWallpaperRequested(overPath, transition, normalizedOrigin);
            return;
        }
        OverviewWallpaperReveal.ReplayFrom(underBmp, overBmp, transition, normalizedOrigin);
        WallpaperPageReveal.ReplayFrom(underBmp, overBmp, transition, normalizedOrigin);
    }

    private void OnDesktopWallpaperTransitionRequested(
        string? oldPath,
        string newPath,
        AuraWallpaperTransition transition,
        Point normalizedOrigin,
        Func<Task> applyAction)
    {
        DesktopWallpaperTransitionWindow.PlayTransition(this, oldPath, newPath, transition, normalizedOrigin, applyAction);
    }

    private void OnToastRequested(string message, bool isError)
    {
        ToastDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, isError ? "AuraDangerBrush" : "AuraSuccessBrush");
        _toastTimer.Stop();
        ToastBanner.IsHitTestVisible = true;

        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        if (AuraMotion.ShouldReduceMotion)
        {
            ToastShift.BeginAnimation(TranslateTransform.YProperty, null);
            ToastShift.Y = 0;
            ToastBanner.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        }
        else
        {
            ToastBanner.BeginAnimation(OpacityProperty, new DoubleAnimation(ToastBanner.Opacity, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
            ToastShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(ToastShift.Y, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        }

        _toastTimer.Start();
    }

    private void HideToast()
    {
        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        ToastBanner.IsHitTestVisible = false;
        ToastBanner.BeginAnimation(OpacityProperty, new DoubleAnimation(ToastBanner.Opacity, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        if (!AuraMotion.ShouldReduceMotion)
        {
            ToastShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(ToastShift.Y, 24, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease }, HandoffBehavior.SnapshotAndReplace);
        }
    }

    private void NavItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string s && int.TryParse(s, out int idx))
        {
            NavigateTo(idx, fromKeyboard: false);
        }
    }

    private void JumpToThemes_Click(object sender, RoutedEventArgs e) => NavigateTo(1, fromKeyboard: false);
    private void JumpToPresets_Click(object sender, RoutedEventArgs e) => NavigateTo(2, fromKeyboard: false);
    private void JumpToAppearance_Click(object sender, RoutedEventArgs e) => NavigateTo(3, fromKeyboard: false);
    private void JumpToWallpapers_Click(object sender, RoutedEventArgs e) => NavigateTo(4, fromKeyboard: false);
    private void JumpToIcons_Click(object sender, RoutedEventArgs e) => NavigateTo(5, fromKeyboard: false);
    private void JumpToDesktop_Click(object sender, RoutedEventArgs e) => NavigateTo(6, fromKeyboard: false);

    private void NavigateTo(int index, bool fromKeyboard)
    {
        int dir = index >= _prevNavIndex ? 1 : -1;
        _prevNavIndex = index;
        _vm.SelectedNavIndex = index;
        MainScroll.ScrollToTop();
        UpdateNavPillPosition(index, instant: fromKeyboard);

        RedrawTextBoxes(StageContainer);

        if (!fromKeyboard)
        {
            AuraMotion.AnimateViewEnter(StageContainer, offsetY: 8.0 * dir, startScale: 0.985, durationMs: 185);
        }
    }

    private void UpdateNavPillPosition(int index, bool instant)
    {
        double targetY = index * 42.0;
        if (instant || AuraMotion.ShouldReduceMotion) _navPillSpring.SnapTo(targetY);
        else _navPillSpring.SetTarget(targetY);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            int idx = e.Key switch
            {
                Key.D1 => 0,
                Key.D2 => 1,
                Key.D3 => 2,
                Key.D4 => 3,
                Key.D5 => 4,
                Key.D6 => 5,
                Key.D7 => 6,
                _ => -1
            };
            if (idx >= 0)
            {
                NavigateTo(idx, fromKeyboard: true);
                e.Handled = true;
            }
        }
    }

    private void ThemeCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ThemeCardViewModel card)
        {
            _vm.SelectAndPreviewTheme(card, new Point(0.5, 0.5));
        }
    }

    private void WallpaperTile_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is WallpaperItemViewModel item)
        {
            _vm.SelectAndPreviewWallpaper(item, _lastClickOrigin);
        }
    }

    private void LiveTile_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is LiveWallpaperItem item) _vm.SelectLive(item, _lastClickOrigin);
    }

    private void WallCat_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string cat) _vm.SelectedWallpaperCategory = cat;
    }

    private void PresetTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string tab) _vm.SelectedPresetTab = tab;
    }

    private void CursorScheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string scheme) _vm.SelectedCursorScheme = scheme;
    }

    private void HeroPreview_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
        {
            var pt = e.GetPosition(fe);
            var norm = new Point(pt.X / fe.ActualWidth, pt.Y / fe.ActualHeight);
            _lastClickOrigin = norm;
            var list = _vm.FilteredWallpapers;
            if (list.Count > 1)
            {
                int curIdx = _vm.SelectedWallpaper != null ? list.IndexOf(_vm.SelectedWallpaper) : 0;
                _vm.SelectAndPreviewWallpaper(list[(curIdx + 1) % list.Count], norm);
            }
        }
    }

    private void WallpaperStage_Click(object sender, MouseButtonEventArgs e) => HeroPreview_Click(sender, e);

    private void RoundedHero_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
        {
            fe.Clip = new RectangleGeometry(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight), 13, 13);
        }
    }

    private void RoundedThumb_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.ActualWidth > 0 && fe.ActualHeight > 0)
        {
            fe.Clip = new RectangleGeometry(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight), 7, 7);
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Captures real rendered WPF screenshots of every page without bypassing real Loaded initialization.
    /// </summary>
    public async void RunDemoCaptureAsync(string outDir)
    {
        try
        {
            Directory.CreateDirectory(outDir);
            Width = 1200;
            Height = 760;
            WindowState = WindowState.Normal;
            await WaitUiAsync(350);

            // 1. Overview (REAL Loaded wallpaper state, no manual SetImageImmediate cheat)
            SaveWindowCapture(Path.Combine(outDir, "center-overview-dark.png"));

            var dark = _vm.Themes.FirstOrDefault(t => t.Id == "aura-dark");
            var light = _vm.Themes.FirstOrDefault(t => t.Id == "aura-light");
            var lav = _vm.Themes.FirstOrDefault(t => t.Id == "aura-lavender");

            // 2. Themes (Aura Light)
            if (light != null) _vm.SelectAndPreviewTheme(light, new Point(0.5, 0.5));
            NavigateTo(1, fromKeyboard: true);
            await WaitUiAsync(240);
            SaveWindowCapture(Path.Combine(outDir, "center-themes-light.png"));

            // 3. Presets (Community in Aura Dark)
            if (dark != null) _vm.SelectAndPreviewTheme(dark, new Point(0.5, 0.5));
            _vm.SelectedPresetTab = "Community";
            NavigateTo(2, fromKeyboard: true);
            await WaitUiAsync(240);
            SaveWindowCapture(Path.Combine(outDir, "center-presets-community-dark.png"));

            // 4. Presets (Personal tab)
            _vm.SelectedPresetTab = "Personal";
            await WaitUiAsync(180);
            SaveWindowCapture(Path.Combine(outDir, "center-presets-personal-dark.png"));

            // 5. Appearance (Mode, Accent, Cursors, Typography)
            NavigateTo(3, fromKeyboard: true);
            await WaitUiAsync(240);
            SaveWindowCapture(Path.Combine(outDir, "center-appearance-dark.png"));

            // 6. Wallpapers (Aura Lavender + Hyprland Grow)
            if (lav != null) _vm.SelectAndPreviewTheme(lav, new Point(0.5, 0.5));
            NavigateTo(4, fromKeyboard: true);
            await WaitUiAsync(240);
            var underBmp = AssetLocator.LoadBitmap(dark?.WallpaperFullPath, 1280);
            var overBmp = AssetLocator.LoadBitmap(lav?.WallpaperFullPath, 1280);
            if (underBmp != null && overBmp != null)
            {
                WallpaperPageReveal.SetPreviewTransitionFrame(underBmp, overBmp, AuraWallpaperTransition.Grow, new Point(0.32, 0.48), 0.52);
            }
            await WaitUiAsync(160);
            SaveWindowCapture(Path.Combine(outDir, "center-wallpapers-hyprland-grow.png"));

            // 7. Icons & Sounds (Zero Aura)
            if (dark != null) _vm.SelectAndPreviewTheme(dark, new Point(0.5, 0.5));
            _vm.SelectedIconMode = AuraIconMode.ZeroAura;
            NavigateTo(5, fromKeyboard: true);
            await WaitUiAsync(260);
            SaveWindowCapture(Path.Combine(outDir, "center-icons-sounds-dark.png"));

            // 7b. Icons & Sounds (Mixed — Zero Aura folders/shell + real Windows file icons)
            _vm.SelectedIconMode = AuraIconMode.Mixed;
            await WaitUiAsync(200);
            SaveWindowCapture(Path.Combine(outDir, "center-icons-mixed.png"));

            // 7c. Icons & Sounds (Windows Stock — real extracted imageres.dll / shell32.dll icons)
            _vm.SelectedIconMode = AuraIconMode.WindowsDefault;
            await WaitUiAsync(220);
            SaveWindowCapture(Path.Combine(outDir, "center-icons-windows-stock.png"));
            _vm.SelectedIconMode = AuraIconMode.ZeroAura;

            // 8. Desktop & Recovery (Taskbar + 7 Serpantinum Widgets + Snapshots)
            NavigateTo(6, fromKeyboard: true);
            await WaitUiAsync(240);
            SaveWindowCapture(Path.Combine(outDir, "center-desktop-recovery-dark.png"));

            // 8b. Reset to stock inline confirmation banner (verify zero overlap!)
            _vm.IsConfirmingReset = true;
            await WaitUiAsync(180);
            MainScroll.ScrollToEnd();
            await WaitUiAsync(140);
            SaveWindowCapture(Path.Combine(outDir, "center-reset-confirm.png"));
            _vm.IsConfirmingReset = false;

            // 9. Standalone Serpantinum-inspired 8-widget visual showcase over new complex 4K Obsidian Veil
            if (dark != null)
            {
                AuraDesktopWidgetWindow.RenderShowcase(
                    dark.WallpaperFullPath,
                    Path.Combine(outDir, "widgets-serpantinum-showcase.png"),
                    Application.Current.Resources,
                    _vm.SelectedFontFamily);

                // 10. 1:1 Floating Dock close-up (pure WPF glass, Gaussian wave hover, custom tooltip, unified Windows 11 logo)
                Color accentColor = TryFindResource("AuraAccentColor") is Color ac ? ac : Color.FromRgb(0x82, 0xAC, 0xD9);
                AuraFloatingDockWindow.RenderDockCloseup(
                    Path.Combine(outDir, "dock-live-closeup.png"),
                    isDark: true,
                    accentColor: accentColor,
                    wallpaperPath: dark.WallpaperFullPath);

                // 11. Optional Custom Start Menu 1:1 close-up
                AuraStartMenuWindow.RenderStartMenuCloseup(
                    Path.Combine(outDir, "start-menu-closeup.png"),
                    isDark: true,
                    accentColor: accentColor,
                    wallpaperPath: dark.WallpaperFullPath);
            }
        }
        finally
        {
            _explicitQuit = true;
            Close();
        }
    }

    private async Task WaitUiAsync(int ms)
    {
        await Task.Delay(ms);
        await Dispatcher.InvokeAsync(() => UpdateLayout(), DispatcherPriority.Render);
    }

    private void SaveWindowCapture(string path)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        int pxW = Math.Max(1, (int)Math.Round(ActualWidth * dpi.DpiScaleX));
        int pxH = Math.Max(1, (int)Math.Round(ActualHeight * dpi.DpiScaleY));
        var rtb = new RenderTargetBitmap(pxW, pxH, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            if (TryFindResource("AuraCanvasBrush") is Brush canvas)
            {
                dc.DrawRectangle(canvas, null, new Rect(0, 0, ActualWidth, ActualHeight));
            }
            dc.DrawRectangle(new VisualBrush(RootBorder), null, new Rect(0, 0, ActualWidth, ActualHeight));
        }
        rtb.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(fs);
    }
}
