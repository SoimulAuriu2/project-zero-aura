using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using ZeroAura.Core.Models;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// Apple-style pure layered translucent glass Floating Dock for Windows 11.
/// Features:
/// - True single-taskbar replacement with 16px floating clearance above the screen edge
/// - Event-driven SetWinEventHook (~60ms) instant refresh when apps open or close
/// - System Tray &amp; Quick Controls cluster between open apps and the clock (| [^] [QS] | HH:mm)
/// - Frosted Tray Popover to focus/close running apps, open Quick Settings, Hidden Icons, Task Manager, or Quit
/// - Grounded critically damped magnification with horizontal neighbor parting and live Windows pin sync
/// </summary>
public sealed partial class AuraFloatingDockWindow : Window
{
    private const double DockCornerRadius = 20.0;
    private const double ShadowMarginLeft = 24.0;
    private const double ShadowMarginTop = 30.0;
    private const double ShadowMarginRight = 24.0;
    private const double ShadowMarginBottom = 16.0;
    private const double DockBottomGap = 16.0;

    private const double MaxHoverScale = 1.18;
    private const double MaxHoverLift = -2.5;
    private const double MaxNeighborParting = 4.5;
    private const double HoverSigma = 34.0;
    private const double HoverHitRadius = 28.0;
    private const string AppsFolderPrefix = @"shell:AppsFolder\";
    private const string SettingsAppId = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
    private const string WindowsTerminalAumid = @"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";

    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int DwmwaCloaked = 14;
    private const int SwHide = 0;
    private const int SwRestore = 9;
    private const int SwMinimize = 6;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint WmClose = 0x0010;
    private const byte VkLwin = 0x5B;
    private const byte VkA = 0x41;
    private const byte VkB = 0x42;
    private const byte VkN = 0x4E;
    private const uint KeyEventFKeyUp = 0x0002;
    private const uint WmGetIcon = 0x007F;
    private const int IconBig = 1;
    private const int IconSmall = 0;
    private const int GclpHicon = -14;
    private const uint ProcessQueryLimitedInfo = 0x1000;

    private const uint EventSystemForeground = 0x0003;
    private const uint EventSystemMinimizeStart = 0x0016;
    private const uint EventSystemMinimizeEnd = 0x0017;
    private const uint EventObjectCreate = 0x8000;
    private const uint EventObjectDestroy = 0x8001;
    private const uint EventObjectShow = 0x8002;
    private const uint EventObjectHide = 0x8003;
    private const uint WineventOutOfContext = 0x0000;
    private const uint WineventSkipOwnProcess = 0x0002;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
    private static extern IntPtr GetClassLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowExW(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeoutW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr result);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow); // never waits: ShowWindow froze the Dock while the other app was busy

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    private sealed class RunningAppEntry
    {
        public IntPtr Hwnd { get; set; }
        public uint Pid { get; set; }
        public string Title { get; set; } = string.Empty;
        public string ExePath { get; set; } = string.Empty;
        public string ExeKey { get; set; } = string.Empty;
        public string AppId { get; set; } = string.Empty;
        public BitmapSource? Icon { get; set; }
        public bool IsActive { get; set; }
        public List<(IntPtr Hwnd, string Title)> Windows { get; } = new();
        public int WindowCount => Windows.Count;
    }

    private sealed class DockItemState : IDisposable
    {
        public FrameworkElement Slot { get; set; } = null!;
        public Border HoverPill { get; set; } = null!;
        public Border IconWrap { get; set; } = null!;
        public Border ActiveDot { get; set; } = null!;
        public ScaleTransform Scale { get; set; } = null!;
        public TranslateTransform Shift { get; set; } = null!;
        public AuraSpringAnimator ScaleSpring { get; set; } = null!;
        public AuraSpringAnimator ShiftYSpring { get; set; } = null!;
        public AuraSpringAnimator ShiftXSpring { get; set; } = null!;
        public string ExeKey { get; set; } = string.Empty;
        public IntPtr MatchedRunningHwnd { get; set; }
        public bool IsPinnedItem { get; set; }
        public bool IsPressed { get; set; }
        public bool IsHovered { get; set; }
        public double LastHoverScale { get; set; } = 1.0;
        public double LastHoverLift { get; set; }
        public double LastHoverShiftX { get; set; }

        public void Dispose()
        {
            ScaleSpring?.Dispose();
            ShiftYSpring?.Dispose();
            ShiftXSpring?.Dispose();
        }
    }

    private readonly Grid _outerHost;
    private readonly Border _capsule;
    private readonly Border _innerBevel;
    private readonly StackPanel _iconRow;
    private readonly StackPanel _pinnedPanel = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _runningPanel = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _divider = new() { Width = 1, Height = 26, Margin = new Thickness(8, 0, 8, 2), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _trayDivider = new() { Width = 1, Height = 22, Margin = new Thickness(8, 0, 6, 2), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _trayPanel = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _trayButton;
    private readonly Border _quickSettingsButton;
    private readonly Border _clockButton;
    private readonly TextBlock _clockText = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly System.Windows.Shapes.Path _trayChevron;
    private readonly RotateTransform _trayChevronRotate = new(0);
    private readonly System.Windows.Shapes.Path _qsGlyph;
    private readonly DispatcherTimer _nativeTrayWatchTimer;
    private volatile bool _nativeTrayGuard;
    private bool _trayOverflowOpen;
    private bool _trayWasOpenOnMouseDown;
    private IntPtr _shellTrayHwnd;
    private IntPtr _overflowHwnd;
    private readonly TranslateTransform _entranceShift = new(0, 24);
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _fastEventDebounce;
    private readonly DispatcherTimer _pinDebounceTimer;
    private readonly WindowsTaskbarPinWatcher _pinWatcher;
    private readonly List<IntPtr> _winEventHooks = new();
    private WinEventDelegate? _winEventProc;
    private readonly Action? _onOpenPersonalization;
    private readonly Action? _onOpenApp;
    private readonly Action? _onRequestQuit;
    private readonly Action<List<AuraDockAppItem>>? _onPinnedAppsChanged;
    private readonly List<DockItemState> _pinnedItems = new();
    private readonly List<DockItemState> _runningItems = new();

    private List<AuraDockAppItem> _pinnedApps;
    private bool _reducedTransparency;
    private bool _replacingNativeTaskbar;
    private readonly string? _secondaryMonitor;

    /// <summary>
    /// Only the main dock hides and restores the Windows taskbars, opens the tray and follows Windows pins.
    /// Docks on other monitors would undo its work or do it twice.
    /// </summary>
    private bool OwnsNativeTaskbar => _replacingNativeTaskbar && _secondaryMonitor == null;

    /// <summary>The monitor this dock is on; null while that monitor is being unplugged.</summary>
    public ScreenAreas.Area? Screen => ScreenAreas.GetAll().FirstOrDefault(a => _secondaryMonitor == null ? a.IsPrimary : a.Device == _secondaryMonitor);
    private bool _autoPauseInGames = true;
    private bool _isDark = true;
    private string _lastUnpinnedSignature = string.Empty;
    private IntPtr _selfHwnd;
    private bool _pointerInside;
    private Point _lastPointerPos;
    private Color _cachedAccentColor;
    private SolidColorBrush? _cachedAccentBrush;

    private static readonly int CurrentPid = Process.GetCurrentProcess().Id;
    private readonly string _ownExeKey = GetNormalizedExeKey(TryGetProcessExePath((uint)CurrentPid));
    private const long WsExAppWindow = 0x00040000;
    private static readonly SolidColorBrush DarkHoverPillBrush = CreateFrozenBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush LightHoverPillBrush = CreateFrozenBrush(Color.FromArgb(0x14, 0x0F, 0x17, 0x2A));
    private static readonly SolidColorBrush DarkDefaultDotBrush = CreateFrozenBrush(Color.FromRgb(0x82, 0xAC, 0xD9));
    private static readonly SolidColorBrush DarkTooltipBgBrush = CreateFrozenBrush(Color.FromArgb(236, 0x1A, 0x1E, 0x28));
    private static readonly SolidColorBrush LightTooltipBgBrush = CreateFrozenBrush(Color.FromArgb(242, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush DarkTooltipBorderBrush = CreateFrozenBrush(Color.FromArgb(62, 255, 255, 255));
    private static readonly SolidColorBrush LightTooltipBorderBrush = CreateFrozenBrush(Color.FromArgb(36, 15, 23, 42));
    private static readonly SolidColorBrush DarkTooltipInkBrush = CreateFrozenBrush(Color.FromRgb(0xF5, 0xF7, 0xFB));
    private static readonly SolidColorBrush LightTooltipInkBrush = CreateFrozenBrush(Color.FromRgb(0x0F, 0x17, 0x2A));
    private static readonly DropShadowEffect DarkTooltipShadow = CreateFrozenShadow(Colors.Black, 10, 2, 0.34);
    private static readonly DropShadowEffect LightTooltipShadow = CreateFrozenShadow(Colors.Black, 10, 2, 0.14);
    private static readonly DoubleAnimation FadeInPillAnim = CreateFrozenFadeAnim(1.0, 100);
    private static readonly DoubleAnimation FadeOutPillAnim = CreateFrozenFadeAnim(0.0, 120);

    private static DoubleAnimation CreateFrozenFadeAnim(double to, int ms)
    {
        var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        anim.Freeze();
        return anim;
    }

    private string _lastClockText = string.Empty;

    // Shortcut path -> app key. Cleared whenever the pins are rebuilt.
    private static readonly Dictionary<string, string> ShortcutKeyCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BitmapSource> _runningIconCache = new(StringComparer.OrdinalIgnoreCase);
    private Action? _onStartButtonClick;

    /// <summary>When the Start button was last pressed, so its click can tell whether that press closed the menu.</summary>
    public DateTime StartPressedUtc { get; private set; }
    private int _refreshTickCount;
    private static BitmapSource? _cachedAuraIcon;
    private static bool _auraIconSearched;

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static DropShadowEffect CreateFrozenShadow(Color c, double blur, double depth, double opacity)
    {
        var eff = new DropShadowEffect
        {
            Color = c,
            BlurRadius = blur,
            ShadowDepth = depth,
            Direction = 270,
            Opacity = opacity,
            RenderingBias = RenderingBias.Performance
        };
        eff.Freeze();
        return eff;
    }

    public void SetCustomStartAction(Action? onStart)
    {
        _onStartButtonClick = onStart;
    }

    public bool AutoPauseInGames
    {
        get => _autoPauseInGames;
        set
        {
            _autoPauseInGames = value;
            RefreshRunningApps();
        }
    }

    public AuraFloatingDockWindow(
        IList<AuraDockAppItem>? pinnedApps,
        bool replacingNativeTaskbar,
        Action? onOpenPersonalization = null,
        Action<List<AuraDockAppItem>>? onPinnedAppsChanged = null,
        bool reducedTransparency = false,
        Action? onRequestQuit = null,
        bool autoPauseInGames = true,
        Action? onStartButtonClick = null,
        string? secondaryMonitor = null,
        Action? onOpenApp = null)
    {
        _secondaryMonitor = secondaryMonitor;
        _pinnedApps = (pinnedApps != null && pinnedApps.Count > 0 ? pinnedApps : AuraTaskbarConfig.CreateDefaultPinnedApps())
            .Select(a => a.Clone()).ToList();
        _replacingNativeTaskbar = replacingNativeTaskbar;
        _onOpenPersonalization = onOpenPersonalization;
        _onOpenApp = onOpenApp ?? onOpenPersonalization;
        _onPinnedAppsChanged = onPinnedAppsChanged;
        _reducedTransparency = reducedTransparency;
        _onRequestQuit = onRequestQuit;
        _autoPauseInGames = autoPauseInGames;
        _onStartButtonClick = onStartButtonClick;

        Title = "ZERO AURA Floating Dock";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        StayRestored.Keep(this);
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;

        _trayChevron = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 1,6 L 5,2 L 9,6"),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 10,
            Height = 8,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _trayChevronRotate
        };
        _trayButton = MakeCompactTrayIconButton(_trayChevron, "Show hidden icons (Windows tray)", isDark: true);
        _trayButton.MouseEnter += (_, _) => _trayButton.Background = _isDark ? DarkHoverPillBrush : LightHoverPillBrush;
        _trayButton.MouseLeave += (_, _) => _trayButton.Background = _trayOverflowOpen ? (_isDark ? DarkHoverPillBrush : LightHoverPillBrush) : Brushes.Transparent;

        _qsGlyph = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 1,3 H 11 M 1,8 H 11 M 4,1.2 V 4.8 M 8,6.2 V 9.8"),
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 13,
            Height = 12,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _quickSettingsButton = MakeCompactTrayIconButton(_qsGlyph, "Quick settings (Win+A)", isDark: true);
        _quickSettingsButton.MouseEnter += (_, _) => _quickSettingsButton.Background = _isDark ? DarkHoverPillBrush : LightHoverPillBrush;
        _quickSettingsButton.MouseLeave += (_, _) => _quickSettingsButton.Background = Brushes.Transparent;
        _quickSettingsButton.MouseLeftButtonUp += (_, _) => SendWinChord(VkA);

        _clockButton = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 4, 7, 4),
            Margin = new Thickness(2, 0, 2, 2),
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _clockText
        };
        _clockButton.ToolTip = MakeCustomToolTip("Notifications & calendar (Win+N)", true);
        ToolTipService.SetInitialShowDelay(_clockButton, 180);
        ToolTipService.SetBetweenShowDelay(_clockButton, 0);
        _clockButton.MouseEnter += (_, _) => _clockButton.Background = _isDark ? DarkHoverPillBrush : LightHoverPillBrush;
        _clockButton.MouseLeave += (_, _) => _clockButton.Background = Brushes.Transparent;
        _clockButton.MouseLeftButtonUp += (_, _) => SendWinChord(VkN);

        _trayPanel.Children.Add(_trayButton);
        _trayPanel.Children.Add(_quickSettingsButton);

        _nativeTrayWatchTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _nativeTrayWatchTimer.Tick += (_, _) =>
        {
            if (!_trayOverflowOpen && !_nativeTrayGuard)
            {
                _nativeTrayWatchTimer.Stop();
                return;
            }
            if (!NativeWindowsTrayHelper.IsOverflowVisible())
            {
                _nativeTrayWatchTimer.Stop();
                SetTrayChevronState(false);
                if (_nativeTrayGuard)
                {
                    _nativeTrayGuard = false;
                    if (OwnsNativeTaskbar) EnforceNativeTaskbarHidden();
                }
            }
        };

        _trayButton.PreviewMouseLeftButtonDown += (_, _) =>
        {
            _trayWasOpenOnMouseDown = _trayOverflowOpen || NativeWindowsTrayHelper.IsOverflowVisible();
        };
        _trayButton.MouseLeftButtonUp += (_, _) => OpenNativeWindowsTrayOverflow(_trayWasOpenOnMouseDown);

        _iconRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _iconRow.Children.Add(_pinnedPanel);
        _iconRow.Children.Add(_divider);
        _iconRow.Children.Add(_runningPanel);
        _iconRow.Children.Add(_trayDivider);
        _iconRow.Children.Add(_trayPanel);
        _iconRow.Children.Add(_clockButton);

        var layerGrid = new Grid();
        _capsule = BuildCapsuleVisual(_iconRow, isDark: true, reducedTransparency: _reducedTransparency, out _innerBevel);
        layerGrid.Children.Add(_capsule);

        _outerHost = new Grid
        {
            Margin = new Thickness(ShadowMarginLeft, ShadowMarginTop, ShadowMarginRight, ShadowMarginBottom),
            Background = Brushes.Transparent,
            RenderTransform = _entranceShift,
            Opacity = 0.0
        };
        _outerHost.Children.Add(layerGrid);

        _capsule.MouseMove += OnDockMouseMove;
        _capsule.MouseLeave += OnDockMouseLeave;

        Content = AddTuckAway(_outerHost);

        _fastEventDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
        _fastEventDebounce.Tick += (_, _) =>
        {
            _fastEventDebounce.Stop();
            RefreshRunningApps();
        };

        _pinDebounceTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
        _pinDebounceTimer.Tick += (_, _) =>
        {
            _pinDebounceTimer.Stop();
            SyncWindowsTaskbarPinDelta();
        };

        _pinWatcher = new WindowsTaskbarPinWatcher();
        _pinWatcher.PinsChanged += () =>
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _pinDebounceTimer.Stop();
                _pinDebounceTimer.Start();
            }));
        };

        SourceInitialized += (_, _) =>
        {
            _selfHwnd = new WindowInteropHelper(this).Handle;
            if (_selfHwnd != IntPtr.Zero)
            {
                long ex = GetWindowLongPtr64(_selfHwnd, GwlExStyle).ToInt64();
                SetWindowLongPtr64(_selfHwnd, GwlExStyle, new IntPtr(ex | WsExToolWindow | WsExNoActivate));
            }
            ApplyThemeStyle(_reducedTransparency, _replacingNativeTaskbar);
            RepositionBottomCenter();
            InstallWinEventHooks();
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        };

        SizeChanged += (_, _) => RepositionBottomCenter();

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
        _refreshTimer.Tick += (_, _) =>
        {
            string nowText = DateTime.Now.ToString("HH:mm");
            if (!string.Equals(_lastClockText, nowText, StringComparison.Ordinal))
            {
                _lastClockText = nowText;
                _clockText.Text = nowText;
            }
            if (OwnsNativeTaskbar && !_nativeTrayGuard)
            {
                EnforceNativeTaskbarHidden();
            }
            RepositionBottomCenter();
            _refreshTickCount++;
            if (AutoPauseInGames && DesktopOcclusionMonitor.Shared.IsFullscreenActiveCached)
            {
                return;
            }
            RefreshRunningApps();
        };

        Loaded += (_, _) =>
        {
            _lastClockText = DateTime.Now.ToString("HH:mm");
            _clockText.Text = _lastClockText;
            if (OwnsNativeTaskbar && !_nativeTrayGuard)
            {
                EnforceNativeTaskbarHidden();
            }
            RefreshRunningApps(forceRebuildPinned: true);
            RepositionBottomCenter();
            PlayEntranceAnimation();
            _refreshTimer.Start();
        };

        Closed += (_, _) =>
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _refreshTimer.Stop();
            _fastEventDebounce.Stop();
            _pinDebounceTimer.Stop();
            _nativeTrayWatchTimer.Stop();
            StopTuckAway();
            _nativeTrayGuard = false;
            UninstallWinEventHooks();
            _pinWatcher.Dispose();
            DisposeItemStates(_pinnedItems);
            DisposeItemStates(_runningItems);
            if (OwnsNativeTaskbar)
            {
                NativeWindowsTrayHelper.RestoreNativeTaskbar();
            }
        };
    }

    private void InstallWinEventHooks()
    {
        if (_winEventHooks.Count > 0) return;
        _shellTrayHwnd = FindWindowW("Shell_TrayWnd", null);
        _winEventProc = OnWinEvent;
        uint flags = WineventOutOfContext | WineventSkipOwnProcess;
        TryAddHook(EventSystemForeground, EventSystemForeground, flags);
        TryAddHook(EventSystemMinimizeStart, EventSystemMinimizeEnd, flags);
        TryAddHook(EventObjectCreate, EventObjectHide, flags);
        TryAddHook(EventObjectLocationChange, EventObjectLocationChange, flags);
    }

    private void TryAddHook(uint min, uint max, uint flags)
    {
        if (_winEventProc == null) return;
        IntPtr h = SetWinEventHook(min, max, IntPtr.Zero, _winEventProc, 0, 0, flags);
        if (h != IntPtr.Zero) _winEventHooks.Add(h);
    }

    private void UninstallWinEventHooks()
    {
        foreach (IntPtr h in _winEventHooks)
        {
            try { UnhookWinEvent(h); } catch { }
        }
        _winEventHooks.Clear();
        _winEventProc = null;
    }

    private void SetTrayChevronState(bool isOpen)
    {
        if (_trayOverflowOpen == isOpen) return;
        _trayOverflowOpen = isOpen;
        if (isOpen)
        {
            _overflowHwnd = NativeWindowsTrayHelper.FindOverflowWindow();
            PlaceTrayOverflow();
        }

        double targetAngle = isOpen ? 180.0 : 0.0;
        if (AuraMotion.ShouldReduceMotion)
        {
            _trayChevronRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            _trayChevronRotate.Angle = targetAngle;
        }
        else
        {
            _trayChevronRotate.BeginAnimation(
                RotateTransform.AngleProperty,
                new DoubleAnimation(targetAngle, TimeSpan.FromMilliseconds(160))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }

        _trayButton.Background = isOpen ? (_isDark ? DarkHoverPillBrush : LightHoverPillBrush) : Brushes.Transparent;
        if (isOpen) _nativeTrayWatchTimer.Start();
        else _nativeTrayWatchTimer.Stop();
    }

    private void PlaceTrayOverflow()
    {
        var (chevron, dockTop) = TrayAnchor();
        NativeWindowsTrayHelper.PositionOverflowAboveChevron(_overflowHwnd, chevron, dockTop);
    }

    private (Point Chevron, int DockTop) TrayAnchor()
    {
        Point chevronCenterPx = new(SystemParameters.PrimaryScreenWidth * 0.5, SystemParameters.PrimaryScreenHeight - 40);
        int dockTopPx = (int)Math.Round(SystemParameters.PrimaryScreenHeight - 72);
        try
        {
            if (_trayButton.ActualWidth > 0 && _trayButton.ActualHeight > 0)
            {
                chevronCenterPx = _trayButton.PointToScreen(new Point(_trayButton.ActualWidth * 0.5, _trayButton.ActualHeight * 0.5));
            }
            if (_capsule.ActualHeight > 0)
            {
                dockTopPx = (int)Math.Round(_capsule.PointToScreen(new Point(0, 0)).Y);
            }
        }
        catch { }
        return (chevronCenterPx, dockTopPx);
    }

    private void OpenNativeWindowsTrayOverflow(bool wasAlreadyOpen)
    {
        var (chevronCenterPx, dockTopPx) = TrayAnchor();
        _ = NativeWindowsTrayHelper.ToggleOverflowAsync(
            chevronCenterPx,
            dockTopPx,
            _replacingNativeTaskbar,
            wasAlreadyOpen,
            guard =>
            {
                _nativeTrayGuard = guard;
            },
            isOpen =>
            {
                Dispatcher.BeginInvoke(new Action(() => SetTrayChevronState(isOpen)));
            });
    }

    private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        // Strict filter before marshaling to UI Dispatcher (saves idle CPU on noisy shell events).
        if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero || hwnd == _selfHwnd) return;
        if (eventType == EventObjectLocationChange)
        {
            // Very frequent while anything moves; only windows that can cover the dock matter.
            if (_appWindows.Contains(hwnd)) CheckCoveredSoon();
            // Explorer drops the clip when it lays its taskbar out again, without showing the window anew.
            else if (hwnd == _shellTrayHwnd && OwnsNativeTaskbar && !_nativeTrayGuard && !NativeWindowsTrayHelper.IsClipped(hwnd)) EnforceNativeTaskbarHidden();
            // Explorer moves its flyout back to its own corner whenever a tray icon comes or goes.
            else if (hwnd == _overflowHwnd && _trayOverflowOpen) PlaceTrayOverflow();
            return;
        }

        // Instant re-hide if Explorer tries to pop Shell_TrayWnd or Shell_SecondaryTrayWnd back up while Dock replaces it.
        if (OwnsNativeTaskbar && !_nativeTrayGuard && (eventType == EventObjectShow || eventType == EventSystemForeground))
        {
            if (_shellTrayHwnd == IntPtr.Zero || !IsWindow(_shellTrayHwnd))
            {
                _shellTrayHwnd = FindWindowW("Shell_TrayWnd", null);
            }

            bool isNativeTaskbar = hwnd == _shellTrayHwnd;
            if (!isNativeTaskbar)
            {
                var clsSb = new StringBuilder(32);
                if (GetClassNameW(hwnd, clsSb, clsSb.Capacity) > 0)
                {
                    string c = clsSb.ToString();
                    isNativeTaskbar = string.Equals(c, "Shell_TrayWnd", StringComparison.Ordinal) ||
                                      string.Equals(c, "Shell_SecondaryTrayWnd", StringComparison.Ordinal);
                }
            }

            if (isNativeTaskbar)
            {
                NativeWindowsTrayHelper.HideNativeTaskbarClipped();
                return;
            }
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            _fastEventDebounce.Stop();
            _fastEventDebounce.Start();
        }), DispatcherPriority.Background);
    }

    /// <summary>The window events above skip our own process, so the main window reports its changes here.</summary>
    public void RefreshSoon()
    {
        _fastEventDebounce.Stop();
        _fastEventDebounce.Start();
    }

    public void UpdatePinnedApps(IList<AuraDockAppItem> apps)
    {
        _pinnedApps = (apps != null && apps.Count > 0 ? apps : AuraTaskbarConfig.CreateDefaultPinnedApps())
            .Select(a => a.Clone()).ToList();
        _lastUnpinnedSignature = string.Empty;
        RefreshRunningApps(forceRebuildPinned: true);
    }

    public void ApplyThemeStyle(bool reducedTransparency, bool? replacingNativeTaskbar = null)
    {
        _reducedTransparency = reducedTransparency;
        if (replacingNativeTaskbar.HasValue) _replacingNativeTaskbar = replacingNativeTaskbar.Value;

        Color surface = TryFindResource("AuraSurfaceColor") is Color c ? c : Color.FromRgb(0x16, 0x1A, 0x24);
        Color ink = TryFindResource("AuraInkPrimaryColor") is Color ik ? ik : Color.FromRgb(0xF5, 0xF7, 0xFB);
        _isDark = (0.299 * surface.R + 0.587 * surface.G + 0.114 * surface.B) / 255.0 < 0.5;

        _capsule.Background = MakeGlassFillBrush(_isDark, surface, reducedTransparency);
        _capsule.BorderBrush = MakeGlassRimBrush(_isDark);
        _innerBevel.BorderBrush = MakeInnerBevelBrush(_isDark);
        _capsule.Effect = MakeDockShadow(_isDark);

        var divBrush = CreateFrozenBrush(Color.FromArgb(
            _isDark ? (byte)54 : (byte)42,
            _isDark ? (byte)255 : (byte)15,
            _isDark ? (byte)255 : (byte)23,
            _isDark ? (byte)255 : (byte)42));
        var inkBrush = CreateFrozenBrush(ink);
        _divider.Background = divBrush;
        _trayDivider.Background = divBrush;
        _clockText.Foreground = inkBrush;
        _trayChevron.Stroke = inkBrush;
        _qsGlyph.Stroke = inkBrush;
        _trayButton.ToolTip = MakeCustomToolTip("Show hidden icons (Windows tray)", _isDark);
        _quickSettingsButton.ToolTip = MakeCustomToolTip("Quick settings (Win+A)", _isDark);
        _clockButton.ToolTip = MakeCustomToolTip("Notifications & calendar (Win+N)", _isDark);

        _trayDivider.Visibility = _replacingNativeTaskbar ? Visibility.Visible : Visibility.Collapsed;
        _trayPanel.Visibility = OwnsNativeTaskbar ? Visibility.Visible : Visibility.Collapsed;
        _clockButton.Visibility = _replacingNativeTaskbar ? Visibility.Visible : Visibility.Collapsed;

        RepositionBottomCenter();
        _lastUnpinnedSignature = string.Empty;
        RefreshRunningApps(forceRebuildPinned: true);
    }

    private static Border MakeCompactTrayIconButton(UIElement glyph, string tooltip, bool isDark)
    {
        var btn = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(1, 0, 1, 2),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Child = glyph
        };
        btn.ToolTip = MakeCustomToolTip(tooltip, isDark);
        ToolTipService.SetInitialShowDelay(btn, 180);
        ToolTipService.SetBetweenShowDelay(btn, 0);
        return btn;
    }

    private static void SendWinChord(byte key)
    {
        try
        {
            keybd_event(VkLwin, 0, 0, UIntPtr.Zero);
            keybd_event(key, 0, 0, UIntPtr.Zero);
            keybd_event(key, 0, KeyEventFKeyUp, UIntPtr.Zero);
            keybd_event(VkLwin, 0, KeyEventFKeyUp, UIntPtr.Zero);
        }
        catch { }
    }

    private void SyncWindowsTaskbarPinDelta()
    {
        if (_secondaryMonitor != null) return;
        if (!_pinWatcher.PollChanges(out List<AuraDockAppItem> added, out List<string> removedTargets))
        {
            return;
        }

        bool changed = false;
        foreach (string removed in removedTargets)
        {
            int idx = _pinnedApps.FindIndex(p => string.Equals(p.TargetPath, removed, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                _pinnedApps.RemoveAt(idx);
                changed = true;
            }
        }
        foreach (var item in added)
        {
            if (IsAppAlreadyPinned(item)) continue;
            _pinnedApps.Add(item.Clone());
            changed = true;
        }
        if (changed)
        {
            NotifyPinnedChanged();
        }
    }

    private void SyncAllWindowsTaskbarPins()
    {
        var winPins = WindowsTaskbarPinWatcher.ReadAllWindowsPinnedApps();
        bool changed = false;
        foreach (var item in winPins)
        {
            if (IsAppAlreadyPinned(item)) continue;
            _pinnedApps.Add(item.Clone());
            changed = true;
        }
        if (changed) NotifyPinnedChanged();
    }

    private bool IsAppAlreadyPinned(AuraDockAppItem candidate)
    {
        string candidateKey = GetNormalizedExeKey(candidate.TargetPath);
        foreach (var existing in _pinnedApps)
        {
            if (string.Equals(existing.TargetPath, candidate.TargetPath, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(candidateKey) && string.Equals(GetNormalizedExeKey(existing.TargetPath), candidateKey, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private void PlayEntranceAnimation()
    {
        if (_tucked) return;
        if (AuraMotion.ShouldReduceMotion)
        {
            _entranceShift.Y = 0;
            _outerHost.Opacity = 1.0;
            return;
        }

        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        _entranceShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(24.0, 0.0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        _outerHost.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
    }

    // Background: WPF has to receive the same display change first, or it still reports the old screen size.
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(RepositionBottomCenter), DispatcherPriority.Background);

    private void RepositionBottomCenter()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        if (_secondaryMonitor != null)
        {
            if (Screen is not { } screen) return;
            Rect area = _replacingNativeTaskbar ? screen.Bounds : screen.Work;
            Left = area.Left + (area.Width - ActualWidth) * 0.5;
            Top = area.Bottom - ActualHeight + ShadowMarginBottom - (_replacingNativeTaskbar ? DockBottomGap : 10.0);
        }
        else if (_replacingNativeTaskbar)
        {
            Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) * 0.5;
            Top = SystemParameters.PrimaryScreenHeight - ActualHeight + ShadowMarginBottom - DockBottomGap;
        }
        else
        {
            var work = SystemParameters.WorkArea;
            Left = work.Left + (work.Width - ActualWidth) * 0.5;
            Top = work.Bottom - ActualHeight + ShadowMarginBottom - 10.0;
        }
    }

    private static void EnforceNativeTaskbarHidden()
    {
        NativeWindowsTrayHelper.HideNativeTaskbarClipped();
    }

    private void OnDockMouseMove(object sender, MouseEventArgs e)
    {
        _pointerInside = true;
        _lastPointerPos = e.GetPosition(_iconRow);
        ApplyWaveMagnification(_lastPointerPos.X);
    }

    private void OnDockMouseLeave(object sender, MouseEventArgs e)
    {
        _pointerInside = false;
        ResetWaveMagnification();
    }

    private void ApplyWaveMagnification(double pointerX)
    {
        if (AuraMotion.ShouldReduceMotion) return;
        const double twoSigmaSq = 2.0 * HoverSigma * HoverSigma;

        DockItemState? closestItem = null;
        double closestDist = double.MaxValue;

        void UpdateList(List<DockItemState> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                if (item.Slot.ActualWidth <= 0) continue;
                Point center = item.Slot.TranslatePoint(new Point(item.Slot.ActualWidth * 0.5, item.Slot.ActualHeight * 0.5), _iconRow);
                double signedDist = center.X - pointerX;
                double dist = Math.Abs(signedDist);

                if (dist < closestDist)
                {
                    closestDist = dist;
                    closestItem = item;
                }

                double g = Math.Exp(-(dist * dist) / twoSigmaSq);
                double targetScale = 1.0 + ((MaxHoverScale - 1.0) * g);
                double targetLift = MaxHoverLift * g;
                double neighborFactor = Math.Min(1.0, dist / 24.0);
                double targetShiftX = Math.Sign(signedDist) * MaxNeighborParting * g * neighborFactor;

                item.LastHoverScale = targetScale;
                item.LastHoverLift = targetLift;
                item.LastHoverShiftX = targetShiftX;
                if (!item.IsPressed)
                {
                    item.ScaleSpring.SetTarget(targetScale);
                    item.ShiftYSpring.SetTarget(targetLift);
                    item.ShiftXSpring.SetTarget(targetShiftX);
                }
            }
        }

        UpdateList(_pinnedItems);
        UpdateList(_runningItems);

        for (int i = 0; i < _pinnedItems.Count; i++)
        {
            var item = _pinnedItems[i];
            SetItemHoverPill(item, ReferenceEquals(item, closestItem) && closestDist <= HoverHitRadius);
        }
        for (int i = 0; i < _runningItems.Count; i++)
        {
            var item = _runningItems[i];
            SetItemHoverPill(item, ReferenceEquals(item, closestItem) && closestDist <= HoverHitRadius);
        }
    }

    private void ResetWaveMagnification()
    {
        foreach (var item in EnumerateAllDockItems())
        {
            item.LastHoverScale = 1.0;
            item.LastHoverLift = 0.0;
            item.LastHoverShiftX = 0.0;
            item.IsPressed = false;
            item.ScaleSpring.SetTarget(1.0);
            item.ShiftYSpring.SetTarget(0.0);
            item.ShiftXSpring.SetTarget(0.0);
            SetItemHoverPill(item, false);
        }
    }

    private static void SetItemHoverPill(DockItemState item, bool hovered)
    {
        if (item.IsHovered == hovered) return;
        item.IsHovered = hovered;
        double targetOpacity = hovered ? 1.0 : 0.0;
        if (AuraMotion.ShouldReduceMotion)
        {
            item.HoverPill.BeginAnimation(OpacityProperty, null);
            item.HoverPill.Opacity = targetOpacity;
            return;
        }
        item.HoverPill.BeginAnimation(
            OpacityProperty,
            hovered ? FadeInPillAnim : FadeOutPillAnim);
    }

    private IEnumerable<DockItemState> EnumerateAllDockItems()
    {
        foreach (var p in _pinnedItems) yield return p;
        foreach (var r in _runningItems) yield return r;
    }

    private static void DisposeItemStates(List<DockItemState> list)
    {
        foreach (var s in list) s.Dispose();
        list.Clear();
    }

    private void RebuildPinnedButtons(Dictionary<string, RunningAppEntry> runningByExe)
    {
        DisposeItemStates(_pinnedItems);
        _pinnedPanel.Children.Clear();

        Color accent = TryFindResource("AuraAccentColor") is Color a ? a : Color.FromRgb(0x82, 0xAC, 0xD9);

        var startMenu = MakeCustomizeMenu();
        var taskManager = new MenuItem { Header = "Task Manager" };
        taskManager.Click += (_, _) =>
        {
            // Throws when the admin prompt is declined.
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { }
        };
        startMenu.Items.Insert(0, taskManager);
        startMenu.Items.Insert(1, new Separator());

        var startItem = MakeDockIconButton(
            "Start", MakeWindows11StartLogo(), false,
            () =>
            {
                if (_onStartButtonClick != null)
                {
                    _onStartButtonClick();
                }
                else
                {
                    keybd_event(VkLwin, 0, 0, UIntPtr.Zero);
                    keybd_event(VkLwin, 0, KeyEventFKeyUp, UIntPtr.Zero);
                }
            },
            isDark: _isDark, menu: startMenu);
        startItem.IsPinnedItem = true;
        startItem.Slot.PreviewMouseLeftButtonDown += (_, _) => StartPressedUtc = DateTime.UtcNow;
        _pinnedItems.Add(startItem);
        _pinnedPanel.Children.Add(startItem.Slot);

        for (int i = 0; i < _pinnedApps.Count; i++)
        {
            int idx = i;
            var app = _pinnedApps[idx];
            string exeKey = GetNormalizedExeKey(app.TargetPath);
            RunningAppEntry? matchedRunning = null;
            if (!string.IsNullOrEmpty(exeKey)) runningByExe.TryGetValue(exeKey, out matchedRunning);

            var icon = MakeImageIcon(ResolvePinnedIcon(app.TargetPath));
            DockItemState? btnRef = null;
            var menu = new ContextMenu();
            if (idx > 0)
            {
                var ml = new MenuItem { Header = "Move left" };
                ml.Click += (_, _) => ReorderPinned(idx, idx - 1);
                menu.Items.Add(ml);
            }
            if (idx < _pinnedApps.Count - 1)
            {
                var mr = new MenuItem { Header = "Move right" };
                mr.Click += (_, _) => ReorderPinned(idx, idx + 1);
                menu.Items.Add(mr);
            }
            var closeRunning = new MenuItem { Header = "Close window" };
            closeRunning.Click += (_, _) =>
            {
                if (btnRef != null && btnRef.MatchedRunningHwnd != IntPtr.Zero)
                {
                    PostMessageW(btnRef.MatchedRunningHwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                    _fastEventDebounce.Stop();
                    _fastEventDebounce.Start();
                }
            };
            menu.Opened += (_, _) => closeRunning.Visibility = (btnRef != null && btnRef.MatchedRunningHwnd != IntPtr.Zero && !RefusesClose(btnRef.MatchedRunningHwnd)) ? Visibility.Visible : Visibility.Collapsed;
            menu.Items.Add(closeRunning);

            var unpin = new MenuItem { Header = $"Unpin {app.Name}" };
            unpin.Click += (_, _) =>
            {
                if (_pinnedApps.Remove(app)) NotifyPinnedChanged();
            };
            menu.Items.Add(unpin);
            menu.Items.Add(new Separator());
            var syncItem = new MenuItem { Header = "Sync Windows taskbar pins" };
            syncItem.Click += (_, _) => SyncAllWindowsTaskbarPins();
            menu.Items.Add(syncItem);
            if (_onOpenPersonalization != null)
            {
                var cust = new MenuItem { Header = "Customize dock..." };
                cust.Click += (_, _) => _onOpenPersonalization();
                menu.Items.Add(cust);
            }

            bool isRunning = matchedRunning != null;
            bool isActive = matchedRunning != null && matchedRunning.IsActive;

            btnRef = MakeDockIconButton(
                app.Name, icon, isRunning,
                () =>
                {
                    if (btnRef != null && btnRef.MatchedRunningHwnd != IntPtr.Zero) ToggleFocusWindow(btnRef.MatchedRunningHwnd);
                    else LaunchPinned(app);
                },
                isHighlighted: isActive, dotColor: accent, isDark: _isDark, menu: menu);
            btnRef.IsPinnedItem = true;
            btnRef.ExeKey = exeKey;
            btnRef.MatchedRunningHwnd = matchedRunning != null ? matchedRunning.Hwnd : IntPtr.Zero;
            AttachPreview(btnRef);
            _pinnedItems.Add(btnRef);
            _pinnedPanel.Children.Add(btnRef.Slot);
        }

        if (_onOpenPersonalization != null)
        {
            runningByExe.TryGetValue(_ownExeKey, out var ownWindow);
            var auraItem = MakeDockIconButton(
                "ZERO AURA", MakeAuraBrandTile(_isDark), ownWindow != null,
                () => _onOpenApp?.Invoke(), dotColor: accent, isDark: _isDark, menu: MakeCustomizeMenu());
            auraItem.IsPinnedItem = true;
            auraItem.ExeKey = _ownExeKey;
            auraItem.MatchedRunningHwnd = ownWindow?.Hwnd ?? IntPtr.Zero;
            _pinnedItems.Add(auraItem);
            _pinnedPanel.Children.Add(auraItem.Slot);
        }
    }

    private ContextMenu MakeCustomizeMenu()
    {
        var m = new ContextMenu();
        var syncItem = new MenuItem { Header = "Sync Windows taskbar pins" };
        syncItem.Click += (_, _) => SyncAllWindowsTaskbarPins();
        m.Items.Add(syncItem);

        if (_onOpenPersonalization != null)
        {
            m.Items.Add(new Separator());
            var item = new MenuItem { Header = "Customize dock apps..." };
            item.Click += (_, _) => _onOpenPersonalization();
            m.Items.Add(item);
        }
        if (_onRequestQuit != null)
        {
            m.Items.Add(new Separator());
            var quit = new MenuItem { Header = "Quit ZERO AURA" };
            quit.Click += (_, _) => _onRequestQuit();
            m.Items.Add(quit);
        }
        return m;
    }

    private void ReorderPinned(int from, int to)
    {
        if (from < 0 || from >= _pinnedApps.Count || to < 0 || to >= _pinnedApps.Count) return;
        var item = _pinnedApps[from];
        _pinnedApps.RemoveAt(from);
        _pinnedApps.Insert(to, item);
        NotifyPinnedChanged();
    }

    private void NotifyPinnedChanged()
    {
        _lastUnpinnedSignature = string.Empty;
        RefreshRunningApps(forceRebuildPinned: true);
        _onPinnedAppsChanged?.Invoke(_pinnedApps.Select(a => a.Clone()).ToList());
    }

    private void RefreshRunningApps(bool forceRebuildPinned = false)
    {
        if (_autoPauseInGames && DesktopOcclusionMonitor.IsFullscreenAppOrGameActive())
        {
            ClosePreview();
            if (Visibility == Visibility.Visible) Visibility = Visibility.Hidden;
            return;
        }
        if (Visibility != Visibility.Visible) Visibility = Visibility.Visible;
        // Raising the dock would put it over an open menu, the dock's own or the Start menu's.
        if (_selfHwnd != IntPtr.Zero && !MenuOpen && !_holdOpen)
        {
            SetWindowPos(_selfHwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }

        if (forceRebuildPinned) ShortcutKeyCache.Clear();
        var allGrouped = EnumerateGroupedRunningWindows();
        UpdateTuck();
        var pinnedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _pinnedApps)
        {
            string k = GetNormalizedExeKey(p.TargetPath);
            if (!string.IsNullOrEmpty(k)) pinnedKeys.Add(k);
        }
        if (_onOpenPersonalization != null) pinnedKeys.Add(_ownExeKey);
        if (pinnedKeys.Contains("wt")) pinnedKeys.Add("windowsterminal");
        if (pinnedKeys.Contains("windowsterminal")) pinnedKeys.Add("wt");

        var runningByExe = new Dictionary<string, RunningAppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in allGrouped)
        {
            if (!string.IsNullOrEmpty(g.ExeKey) && !runningByExe.ContainsKey(g.ExeKey))
            {
                runningByExe[g.ExeKey] = g;
            }
            if (g.AppId.Length > 0 && !runningByExe.ContainsKey(g.AppId))
            {
                runningByExe[g.AppId] = g;
            }
        }
        if (runningByExe.TryGetValue("windowsterminal", out var wtEntry) && !runningByExe.ContainsKey("wt"))
        {
            runningByExe["wt"] = wtEntry;
        }
        if (runningByExe.TryGetValue("wt", out var wtAlias) && !runningByExe.ContainsKey("windowsterminal"))
        {
            runningByExe["windowsterminal"] = wtAlias;
        }

        Color accent = TryFindResource("AuraAccentColor") is Color a ? a : Color.FromRgb(0x82, 0xAC, 0xD9);

        if (forceRebuildPinned || _pinnedItems.Count == 0)
        {
            RebuildPinnedButtons(runningByExe);
        }
        else
        {
            UpdatePinnedIndicatorsInPlace(runningByExe, accent);
        }

        var unpinnedRunning = allGrouped.Where(e => !pinnedKeys.Contains(e.ExeKey) && !pinnedKeys.Contains(e.AppId)).ToList();
        string OrderKey(RunningAppEntry e) => e.ExePath.Length > 0 || e.AppId.Length > 0 ? e.AppId + "|" + e.ExePath : "pid:" + e.Pid;
        KeepOrder(_runningOrder, unpinnedRunning.Select(OrderKey));
        unpinnedRunning = unpinnedRunning.OrderBy(e => _runningOrder.IndexOf(OrderKey(e))).ToList();
        string unpinnedSig = string.Join("|", unpinnedRunning.Select(e => $"{e.ExeKey}:{e.Hwnd}:{(e.IsActive ? 1 : 0)}:{e.WindowCount}"));
        if (!forceRebuildPinned && unpinnedSig == _lastUnpinnedSignature) return;
        _lastUnpinnedSignature = unpinnedSig;

        DisposeItemStates(_runningItems);
        _runningPanel.Children.Clear();
        _divider.Visibility = unpinnedRunning.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var entry in unpinnedRunning)
        {
            BitmapSource? resolvedIcon = GetCachedRunningIcon(entry);
            var icon = resolvedIcon != null ? MakeImageIcon(resolvedIcon) : MakeImageIcon(NativeStockIconExtractor.GetStockIcon("explorer"));
            var hwnd = entry.Hwnd;

            var menu = new ContextMenu();
            bool isStoreApp = WindowAppId.IsPackaged(entry.AppId);
            if (isStoreApp || (!string.IsNullOrWhiteSpace(entry.ExePath) && File.Exists(entry.ExePath)))
            {
                string exe = isStoreApp ? AppsFolderPrefix + entry.AppId : entry.ExePath;
                string appName = isStoreApp
                    ? NativeStockIconExtractor.GetShellItemDisplayName(exe) ?? entry.Title
                    : System.IO.Path.GetFileNameWithoutExtension(exe);
                var pin = new MenuItem { Header = $"Pin {appName} to dock" };
                pin.Click += (_, _) =>
                {
                    if (!_pinnedApps.Any(p => string.Equals(p.TargetPath, exe, StringComparison.OrdinalIgnoreCase)))
                    {
                        _pinnedApps.Add(new AuraDockAppItem { Name = appName, TargetPath = exe });
                        NotifyPinnedChanged();
                    }
                };
                menu.Items.Add(pin);
            }
            var closeItem = new MenuItem { Header = "Close window" };
            closeItem.Click += (_, _) =>
            {
                PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                _fastEventDebounce.Stop();
                _fastEventDebounce.Start();
            };
            if (!RefusesClose(hwnd)) menu.Items.Add(closeItem);

            string tip = entry.WindowCount > 1 ? $"{entry.Title} ({entry.WindowCount} windows)" : entry.Title;
            var btn = MakeDockIconButton(tip, icon, true, () => ToggleFocusWindow(hwnd), isHighlighted: entry.IsActive, dotColor: accent, isDark: _isDark, menu: menu);
            btn.ExeKey = entry.ExeKey;
            btn.MatchedRunningHwnd = hwnd;
            AttachPreview(btn);
            _runningItems.Add(btn);
            _runningPanel.Children.Add(btn.Slot);
        }

        if (_pointerInside)
        {
            Dispatcher.BeginInvoke(new Action(() => ApplyWaveMagnification(_lastPointerPos.X)), DispatcherPriority.Loaded);
        }
    }

    private SolidColorBrush GetAccentBrush(Color accent)
    {
        if (_cachedAccentBrush != null && _cachedAccentColor == accent) return _cachedAccentBrush;
        _cachedAccentColor = accent;
        _cachedAccentBrush = new SolidColorBrush(accent);
        _cachedAccentBrush.Freeze();
        return _cachedAccentBrush;
    }

    private void UpdatePinnedIndicatorsInPlace(Dictionary<string, RunningAppEntry> runningByExe, Color accent)
    {
        var accentBrush = GetAccentBrush(accent);
        foreach (var item in _pinnedItems)
        {
            if (string.IsNullOrEmpty(item.ExeKey))
            {
                item.MatchedRunningHwnd = IntPtr.Zero;
                continue;
            }

            if (runningByExe.TryGetValue(item.ExeKey, out var entry))
            {
                item.MatchedRunningHwnd = entry.Hwnd;
                item.ActiveDot.Opacity = 1.0;
                item.ActiveDot.Width = entry.IsActive ? 12 : 4;
                item.ActiveDot.Background = accentBrush;
            }
            else
            {
                item.MatchedRunningHwnd = IntPtr.Zero;
                item.ActiveDot.Opacity = 0.0;
                item.ActiveDot.Width = 4;
            }
        }
    }

    private BitmapSource? GetCachedRunningIcon(RunningAppEntry entry)
    {
        // Classic Store apps all share one host exe, so their icon belongs to the app ID.
        bool isStoreApp = WindowAppId.IsPackaged(entry.AppId);
        string cacheKey = isStoreApp ? entry.AppId : entry.ExePath;
        if (!string.IsNullOrEmpty(cacheKey) && _runningIconCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }
        var extracted = (isStoreApp ? NativeStockIconExtractor.GetShellItemIcon(AppsFolderPrefix + entry.AppId, 64) : null)
            ?? TryGetWindowIcon(entry.Hwnd)
            // Apps run as admin do not answer WM_GETICON, and some set no window icon at all.
            ?? NativeStockIconExtractor.GetShellItemIcon(entry.ExePath, 64);
        if (extracted != null && !string.IsNullOrEmpty(cacheKey))
        {
            if (_runningIconCache.Count > 48) _runningIconCache.Clear();
            _runningIconCache[cacheKey] = extracted;
        }
        return extracted;
    }

    private List<RunningAppEntry> EnumerateGroupedRunningWindows()
    {
        var raw = new List<RunningAppEntry>();
        _appWindows.Clear();
        IntPtr fg = GetForegroundWindow();

        EnumWindows((hwnd, _) =>
        {
            if (hwnd == _selfHwnd) return true;
            if (!IsWindowVisible(hwnd)) return true;
            if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;

            long ex = GetWindowLongPtr64(hwnd, GwlExStyle).ToInt64();
            if ((ex & WsExToolWindow) != 0) return true;

            var titleSb = new StringBuilder(160);
            if (GetWindowTextW(hwnd, titleSb, titleSb.Capacity) <= 0) return true;
            string title = titleSb.ToString();

            var clsSb = new StringBuilder(64);
            GetClassNameW(hwnd, clsSb, clsSb.Capacity);
            string cls = clsSb.ToString();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow") return true;

            GetWindowThreadProcessId(hwnd, out uint pid);
            // Of our own windows only the main one counts; in the tray it is hidden and was skipped above.
            if (pid == (uint)CurrentPid && (ex & WsExAppWindow) == 0) return true;

            string exePath = TryGetProcessExePath(pid);
            string exeKey = GetNormalizedExeKey(exePath);
            string appId = WindowAppId.Get(hwnd, pid);
            if (appId.Length > 0 && exeKey == "applicationframehost") exeKey = appId;

            if ((ex & WsExTransparent) == 0) _appWindows.Add(hwnd);
            raw.Add(new RunningAppEntry
            {
                Hwnd = hwnd,
                Pid = pid,
                Title = title,
                ExePath = exePath,
                ExeKey = exeKey,
                AppId = appId,
                Icon = null,
                IsActive = hwnd == fg
            });
            return true;
        }, IntPtr.Zero);

        var grouped = new List<RunningAppEntry>();
        var seen = new Dictionary<string, RunningAppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in raw)
        {
            string groupKey = WindowAppId.IsPackaged(entry.AppId) ? entry.AppId
                : !string.IsNullOrEmpty(entry.ExePath)
                ? entry.ExePath.ToLowerInvariant()
                : $"pid:{entry.Pid}";

            if (seen.TryGetValue(groupKey, out var existing))
            {
                existing.Windows.Add((entry.Hwnd, entry.Title));
                if (entry.IsActive)
                {
                    existing.IsActive = true;
                    existing.Hwnd = entry.Hwnd;
                    existing.Title = entry.Title;
                }
                if (existing.Icon == null && entry.Icon != null)
                {
                    existing.Icon = entry.Icon;
                }
            }
            else
            {
                entry.Windows.Add((entry.Hwnd, entry.Title));
                seen[groupKey] = entry;
                grouped.Add(entry);
            }
        }

        return grouped;
    }

    private static string GetNormalizedExeKey(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return string.Empty;
        string t = target!.Trim();
        if (t.Equals("ms-settings:", StringComparison.OrdinalIgnoreCase)) return SettingsAppId;
        if (t.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return t.Substring(AppsFolderPrefix.Length).ToLowerInvariant();
        }
        if (ShortcutKeyCache.TryGetValue(t, out string? cachedKey)) return cachedKey;
        try
        {
            if (t.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(t))
            {
                string? resolved = NativeStockIconExtractor.ResolveShortcutTargetPath(t);
                string key = System.IO.Path.GetFileNameWithoutExtension(string.IsNullOrWhiteSpace(resolved) ? t : resolved)!.ToLowerInvariant();
                ShortcutKeyCache[t] = key;
                return key;
            }
            string name = System.IO.Path.GetFileNameWithoutExtension(t);
            return string.IsNullOrWhiteSpace(name) ? string.Empty : name.ToLowerInvariant();
        }
        catch { return string.Empty; }
    }

    private static string TryGetProcessExePath(uint pid)
    {
        IntPtr h = OpenProcess(ProcessQueryLimitedInfo, false, pid);
        if (h == IntPtr.Zero) return string.Empty;
        try
        {
            var sb = new StringBuilder(512);
            int size = sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString(0, size) : string.Empty;
        }
        catch { return string.Empty; }
        finally { CloseHandle(h); }
    }

    private static BitmapSource? ResolvePinnedIcon(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return NativeStockIconExtractor.GetStockIcon("explorer");
        if (target.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) return NativeStockIconExtractor.GetStockIcon("explorer");
        if (target.Equals("ms-settings:", StringComparison.OrdinalIgnoreCase)) return NativeStockIconExtractor.GetStockIcon("settings");
        if (target.Equals("wt.exe", StringComparison.OrdinalIgnoreCase) ||
            target.EndsWith("\\wt.exe", StringComparison.OrdinalIgnoreCase))
        {
            return ResolveRealTerminalIcon();
        }
        return NativeStockIconExtractor.GetShellItemIcon(target, 64)
            ?? NativeStockIconExtractor.GetFileIcon(target)
            ?? NativeStockIconExtractor.GetStockIcon("file-generic");
    }

    private static BitmapSource? ResolveRealTerminalIcon()
    {
        var wtIcon = NativeStockIconExtractor.GetShellItemIcon(WindowsTerminalAumid, 64);
        if (wtIcon != null) return wtIcon;

        string sysRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string[] candidates = new[]
        {
            System.IO.Path.Combine(sysRoot, "System32", "WindowsPowerShell", "v1.0", "powershell.exe"),
            System.IO.Path.Combine(sysRoot, "System32", "cmd.exe")
        };
        foreach (string path in candidates)
        {
            if (File.Exists(path))
            {
                var icon = NativeStockIconExtractor.GetFileIcon(path);
                if (icon != null) return icon;
            }
        }
        return NativeStockIconExtractor.GetStockIcon("file-code");
    }

    private static BitmapSource? LoadBundledAuraIcon()
    {
        if (_auraIconSearched) return _cachedAuraIcon;
        _auraIconSearched = true;

        try
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

            var candidates = new List<string>
            {
                System.IO.Path.Combine(baseDir, "assets", "brand", "zero-aura.ico"),
                string.IsNullOrWhiteSpace(local) ? string.Empty : System.IO.Path.Combine(local, "ZeroAura", "assets", "brand", "zero-aura.ico"),
                string.IsNullOrWhiteSpace(pf) ? string.Empty : System.IO.Path.Combine(pf, "Zero Aura", "assets", "brand", "zero-aura.ico")
            };

            var dir = new DirectoryInfo(baseDir);
            for (int i = 0; i < 8 && dir != null; i++)
            {
                candidates.Add(System.IO.Path.Combine(dir.FullName, "assets", "brand", "zero-aura.ico"));
                dir = dir.Parent;
            }

            string? found = candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
            if (found != null)
            {
                using var fs = new FileStream(found, FileMode.Open, FileAccess.Read, FileShare.Read);
                var decoder = new IconBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count > 0)
                {
                    BitmapFrame best = decoder.Frames
                        .Where(f => f.PixelWidth >= 64)
                        .OrderBy(f => f.PixelWidth)
                        .FirstOrDefault()
                        ?? decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
                    best.Freeze();
                    _cachedAuraIcon = best;
                }
            }
        }
        catch { }

        return _cachedAuraIcon;
    }

    private static void LaunchPinned(AuraDockAppItem app)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(app.TargetPath)) return;
            if (app.TargetPath.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(SystemPrograms.StartInfo("explorer.exe", app.TargetPath));
                return;
            }
            if (app.TargetPath.Equals("wt.exe", StringComparison.OrdinalIgnoreCase))
            {
                try { Process.Start(SystemPrograms.StartInfo("wt.exe", app.Arguments)); return; }
                catch { Process.Start(SystemPrograms.StartInfo("powershell.exe")); return; }
            }
            Process.Start(SystemPrograms.StartInfo(app.TargetPath, app.Arguments));
        }
        catch (Exception ex) { SystemPrograms.ReportLaunchFailure(app.TargetPath, ex); }
    }

    private static void ToggleFocusWindow(IntPtr hwnd)
    {
        try
        {
            if (GetForegroundWindow() == hwnd && !IsIconic(hwnd)) ShowWindowAsync(hwnd, SwMinimize);
            else BringToFront(hwnd);
        }
        catch { }
    }

    private static void BringToFront(IntPtr hwnd)
    {
        // The Alt+Tab call: it also restores apps running as administrator (Task Manager), which ignore a
        // restore request from us, and it does not wait on a busy app.
        if (IsIconic(hwnd)) SwitchToThisWindow(hwnd, true);
        else SetForegroundWindow(hwnd);
    }

    [DllImport("user32.dll")]
    private static extern void SwitchToThisWindow(IntPtr hWnd, [MarshalAs(UnmanagedType.Bool)] bool altTab);

    // Open apps keep their place in the Dock. Windows lists them front to back, so the icons swapped under the pointer.
    private readonly List<string> _runningOrder = new();

    public static void KeepOrder(List<string> order, IEnumerable<string> present)
    {
        var now = present.ToList();
        order.RemoveAll(key => !now.Contains(key));
        order.AddRange(now.Where(key => !order.Contains(key)).ToList());
    }

    private static BitmapSource? TryGetWindowIcon(IntPtr hwnd)
    {
        try
        {
            IntPtr hIcon = IntPtr.Zero;
            SendMessageTimeoutW(hwnd, WmGetIcon, new IntPtr(IconBig), IntPtr.Zero, 0x0002, 80, out hIcon);
            if (hIcon == IntPtr.Zero) SendMessageTimeoutW(hwnd, WmGetIcon, new IntPtr(IconSmall), IntPtr.Zero, 0x0002, 80, out hIcon);
            if (hIcon == IntPtr.Zero) hIcon = GetClassLongPtr64(hwnd, GclpHicon);
            if (hIcon == IntPtr.Zero) return null;

            var bmp = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            if (bmp.CanFreeze) bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static Border BuildCapsuleVisual(FrameworkElement row, bool isDark, bool reducedTransparency, out Border innerBevel)
    {
        var grid = new Grid();
        var contentHost = new Border
        {
            Padding = new Thickness(12, 7, 12, 5),
            Child = row
        };
        innerBevel = new Border
        {
            CornerRadius = new CornerRadius(DockCornerRadius - 1.0),
            Margin = new Thickness(1),
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = MakeInnerBevelBrush(isDark),
            IsHitTestVisible = false
        };
        grid.Children.Add(innerBevel);
        grid.Children.Add(contentHost);

        Color surface = isDark ? Color.FromRgb(0x16, 0x1A, 0x24) : Color.FromRgb(0xF6, 0xF8, 0xFC);
        return new Border
        {
            CornerRadius = new CornerRadius(DockCornerRadius),
            BorderThickness = new Thickness(1),
            BorderBrush = MakeGlassRimBrush(isDark),
            Background = MakeGlassFillBrush(isDark, surface, reducedTransparency),
            Effect = MakeDockShadow(isDark),
            Child = grid
        };
    }

    private static DropShadowEffect MakeDockShadow(bool isDark)
    {
        var eff = new DropShadowEffect
        {
            Color = isDark ? Colors.Black : Color.FromRgb(0x18, 0x22, 0x35),
            BlurRadius = 22,
            ShadowDepth = 6,
            Direction = 270,
            Opacity = isDark ? 0.46 : 0.18,
            RenderingBias = RenderingBias.Performance
        };
        eff.Freeze();
        return eff;
    }

    private static Brush MakeGlassFillBrush(bool isDark, Color surface, bool reducedTransparency)
    {
        if (reducedTransparency)
        {
            var solid = new SolidColorBrush(Color.FromArgb(245, surface.R, surface.G, surface.B));
            solid.Freeze();
            return solid;
        }

        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        if (isDark)
        {
            byte topR = (byte)Math.Min(255, surface.R + 12);
            byte topG = (byte)Math.Min(255, surface.G + 14);
            byte topB = (byte)Math.Min(255, surface.B + 18);
            b.GradientStops.Add(new GradientStop(Color.FromArgb(216, topR, topG, topB), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(204, surface.R, surface.G, surface.B), 0.55));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(212, (byte)Math.Max(0, surface.R - 6), (byte)Math.Max(0, surface.G - 6), (byte)Math.Max(0, surface.B - 6)), 1.0));
        }
        else
        {
            b.GradientStops.Add(new GradientStop(Color.FromArgb(228, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(214, 240, 244, 250), 1.0));
        }
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush MakeGlassRimBrush(bool isDark)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        if (isDark)
        {
            b.GradientStops.Add(new GradientStop(Color.FromArgb(90, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(28, 255, 255, 255), 0.38));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(20, 255, 255, 255), 1.0));
        }
        else
        {
            b.GradientStops.Add(new GradientStop(Color.FromArgb(220, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(64, 145, 160, 185), 1.0));
        }
        b.Freeze();
        return b;
    }

    private static Brush MakeInnerBevelBrush(bool isDark)
    {
        var b = new SolidColorBrush(Color.FromArgb(isDark ? (byte)36 : (byte)150, 255, 255, 255));
        b.Freeze();
        return b;
    }

    private static UIElement MakeWindows11StartLogo()
    {
        const double size = 19.0;
        const double gap = 1.5;
        double pane = (size - gap) * 0.5;
        const double r = 0.7;

        var group = new GeometryGroup();
        group.Children.Add(new RectangleGeometry(new Rect(0, 0, pane, pane), r, r));
        group.Children.Add(new RectangleGeometry(new Rect(pane + gap, 0, pane, pane), r, r));
        group.Children.Add(new RectangleGeometry(new Rect(0, pane + gap, pane, pane), r, r));
        group.Children.Add(new RectangleGeometry(new Rect(pane + gap, pane + gap, pane, pane), r, r));
        group.Freeze();

        var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x60, 0xCD, 0xFF), 0.0));
        grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x28, 0xA2, 0xF2), 0.52));
        grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x00, 0x78, 0xD4), 1.0));
        grad.Freeze();

        return new System.Windows.Shapes.Path
        {
            Width = size,
            Height = size,
            Data = group,
            Fill = grad,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private static UIElement MakeAuraBrandTile(bool isDark)
    {
        var bmp = LoadBundledAuraIcon();
        if (bmp != null)
        {
            var img = new Image
            {
                Source = bmp,
                Width = 30,
                Height = 30,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }
        return MakeAuraOrbFallback();
    }

    private static UIElement MakeAuraOrbFallback()
    {
        var g = new Grid { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(new Ellipse { Stroke = Brushes.White, StrokeThickness = 1.6 });
        g.Children.Add(new Line { X1 = 3.5, Y1 = 14.5, X2 = 14.5, Y2 = 3.5, Stroke = new SolidColorBrush(Color.FromRgb(0x82, 0xAC, 0xD9)), StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        return g;
    }

    private static Border MakeFrostedTooltipContent(string text, bool isDark)
    {
        return new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 4.5, 10, 5),
            BorderThickness = new Thickness(1),
            BorderBrush = isDark ? DarkTooltipBorderBrush : LightTooltipBorderBrush,
            Background = isDark ? DarkTooltipBgBrush : LightTooltipBgBrush,
            Effect = isDark ? DarkTooltipShadow : LightTooltipShadow,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = isDark ? DarkTooltipInkBrush : LightTooltipInkBrush
            }
        };
    }

    private static ToolTip MakeCustomToolTip(string text, bool isDark)
    {
        return new ToolTip
        {
            Placement = PlacementMode.Top,
            VerticalOffset = -14,
            HasDropShadow = false,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Content = MakeFrostedTooltipContent(text, isDark)
        };
    }

    private static DockItemState MakeDockIconButton(
        string tooltip, UIElement iconContent, bool isActive, Action? onClick,
        bool isHighlighted = false, Color? dotColor = null, bool isDark = true, ContextMenu? menu = null)
    {
        var scale = new ScaleTransform(1.0, 1.0);
        var shift = new TranslateTransform(0.0, 0.0);
        var tg = new TransformGroup();
        tg.Children.Add(scale);
        tg.Children.Add(shift);

        var hoverPill = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(10),
            Background = isDark ? DarkHoverPillBrush : LightHoverPillBrush,
            Opacity = 0.0,
            IsHitTestVisible = false
        };

        var iconWrap = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(10),
            Background = Brushes.Transparent,
            Child = iconContent,
            RenderTransformOrigin = new Point(0.5, 0.85),
            RenderTransform = tg
        };

        var slotLayer = new Grid { Width = 40, Height = 40 };
        slotLayer.Children.Add(hoverPill);
        slotLayer.Children.Add(iconWrap);

        var dot = new Border
        {
            Width = isHighlighted ? 12 : 4,
            Height = 3,
            Margin = new Thickness(0, 2, 0, 0),
            CornerRadius = new CornerRadius(1.5),
            Background = dotColor.HasValue ? CreateFrozenBrush(dotColor.Value) : DarkDefaultDotBrush,
            Opacity = isActive ? 1.0 : 0.0,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var stack = new StackPanel
        {
            Margin = new Thickness(3, 0, 3, 0),
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            ContextMenu = menu
        };
        stack.ToolTip = MakeCustomToolTip(tooltip, isDark);
        ToolTipService.SetInitialShowDelay(stack, 180);
        ToolTipService.SetBetweenShowDelay(stack, 0);
        ToolTipService.SetShowDuration(stack, 4000);

        stack.Children.Add(slotLayer);
        stack.Children.Add(dot);

        var state = new DockItemState
        {
            Slot = stack,
            HoverPill = hoverPill,
            IconWrap = iconWrap,
            ActiveDot = dot,
            Scale = scale,
            Shift = shift
        };
        state.ScaleSpring = new AuraSpringAnimator(1.0, v =>
        {
            scale.ScaleX = v;
            scale.ScaleY = v;
        }, dampingRatio: 1.0, response: 0.14, epsilon: 0.002);
        state.ShiftYSpring = new AuraSpringAnimator(0.0, v => shift.Y = v, dampingRatio: 1.0, response: 0.14, epsilon: 0.05);
        state.ShiftXSpring = new AuraSpringAnimator(0.0, v => shift.X = v, dampingRatio: 1.0, response: 0.14, epsilon: 0.05);

        if (onClick != null)
        {
            stack.MouseLeftButtonDown += (_, _) =>
            {
                state.IsPressed = true;
                state.ScaleSpring.SetTarget(0.92);
                state.ShiftYSpring.SetTarget(0.5);
            };
            stack.MouseLeftButtonUp += (_, _) =>
            {
                bool wasPressed = state.IsPressed;
                state.IsPressed = false;
                if (!AuraMotion.ShouldReduceMotion)
                {
                    state.ScaleSpring.SetTarget(state.LastHoverScale, injectVelocity: 1.6);
                    state.ShiftYSpring.SetTarget(state.LastHoverLift, injectVelocity: -30.0);
                    state.ShiftXSpring.SetTarget(state.LastHoverShiftX);
                }
                else
                {
                    state.ScaleSpring.SnapTo(1.0);
                    state.ShiftYSpring.SnapTo(0.0);
                    state.ShiftXSpring.SnapTo(0.0);
                }

                if (wasPressed && stack.IsMouseOver) onClick();
            };
        }

        return state;
    }

    private static UIElement MakeImageIcon(BitmapSource? src)
    {
        if (src == null) return MakeAuraBrandTile(true);
        var img = new Image
        {
            Source = src,
            Width = 28,
            Height = 28,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }

    public static FrameworkElement BuildShowcasePreview(bool isDark, Color accentColor, int? waveHoverIndex = null)
    {
        var pinned = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var allItems = new List<DockItemState>();

        void AddPinned(string tip, UIElement icon, bool active, bool highlighted = false)
        {
            var st = MakeDockIconButton(tip, icon, active, null, isHighlighted: highlighted, dotColor: accentColor, isDark: isDark);
            allItems.Add(st);
            pinned.Children.Add(st.Slot);
        }

        AddPinned("Start", MakeWindows11StartLogo(), false);
        AddPinned("File Explorer", MakeImageIcon(NativeStockIconExtractor.GetStockIcon("explorer")), true);
        AddPinned("Terminal", MakeImageIcon(ResolveRealTerminalIcon()), true, highlighted: true);
        AddPinned("Settings", MakeImageIcon(NativeStockIconExtractor.GetStockIcon("settings")), false);
        AddPinned("ZERO AURA", MakeAuraBrandTile(isDark), true);

        Color divCol = Color.FromArgb(isDark ? (byte)54 : (byte)42, isDark ? (byte)255 : (byte)15, isDark ? (byte)255 : (byte)23, isDark ? (byte)255 : (byte)42);
        Color inkCol = isDark ? Color.FromRgb(0xF5, 0xF7, 0xFB) : Color.FromRgb(0x0F, 0x17, 0x2A);

        var div = new Border { Width = 1, Height = 26, Margin = new Thickness(8, 0, 8, 2), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(divCol) };
        var run = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var browserItem = MakeDockIconButton("Browser", MakeImageIcon(NativeStockIconExtractor.GetStockIcon("network")), true, null, dotColor: accentColor, isDark: isDark);
        allItems.Add(browserItem);
        run.Children.Add(browserItem.Slot);

        var trayDiv = new Border { Width = 1, Height = 22, Margin = new Thickness(8, 0, 6, 2), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(divCol) };
        var trayPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var chev = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 1,6 L 5,2 L 9,6"), Stroke = new SolidColorBrush(inkCol), StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 10, Height = 8, Stretch = Stretch.Uniform };
        var qs = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 1,3 H 11 M 1,8 H 11 M 4,1.2 V 4.8 M 8,6.2 V 9.8"), Stroke = new SolidColorBrush(inkCol), StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 13, Height = 12, Stretch = Stretch.Uniform };
        trayPanel.Children.Add(MakeCompactTrayIconButton(chev, "Show hidden icons (Windows tray)", isDark));
        trayPanel.Children.Add(MakeCompactTrayIconButton(qs, "Quick settings (Win+A)", isDark));

        var clk = new TextBlock
        {
            Text = "10:09",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(inkCol),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 6, 2)
        };

        if (waveHoverIndex.HasValue)
        {
            int targetIdx = waveHoverIndex.Value;
            const double twoSigmaSq = 2.0 * HoverSigma * HoverSigma;
            for (int i = 0; i < allItems.Count; i++)
            {
                double signedDist = (i - targetIdx) * 46.0;
                double dist = Math.Abs(signedDist);
                double g = Math.Exp(-(dist * dist) / twoSigmaSq);
                double s = 1.0 + ((MaxHoverScale - 1.0) * g);
                double l = MaxHoverLift * g;
                double neighborFactor = Math.Min(1.0, dist / 24.0);
                double sx = Math.Sign(signedDist) * MaxNeighborParting * g * neighborFactor;

                allItems[i].Scale.ScaleX = s;
                allItems[i].Scale.ScaleY = s;
                allItems[i].Shift.Y = l;
                allItems[i].Shift.X = sx;
                if (i == targetIdx) allItems[i].HoverPill.Opacity = 1.0;
            }
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(pinned);
        row.Children.Add(div);
        row.Children.Add(run);
        row.Children.Add(trayDiv);
        row.Children.Add(trayPanel);
        row.Children.Add(clk);

        var cap = BuildCapsuleVisual(row, isDark, reducedTransparency: false, out _);
        foreach (var it in allItems) it.Dispose();
        return cap;
    }

    public static void RenderDockCloseup(string outPath, bool isDark, Color accentColor, string? wallpaperPath = null)
    {
        const int width = 800;
        const int height = 186;

        var root = new Canvas { Width = width, Height = height };
        if (!string.IsNullOrWhiteSpace(wallpaperPath) && File.Exists(wallpaperPath))
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(wallpaperPath, UriKind.Absolute);
            bi.DecodePixelWidth = 1280;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            bi.Freeze();

            root.Children.Add(new Image { Source = bi, Width = width, Height = height, Stretch = Stretch.UniformToFill });
            root.Children.Add(new Rectangle { Width = width, Height = height, Fill = new SolidColorBrush(Color.FromArgb(isDark ? (byte)64 : (byte)36, 8, 12, 20)) });
        }
        else
        {
            root.Background = isDark
                ? new LinearGradientBrush(Color.FromRgb(0x11, 0x16, 0x22), Color.FromRgb(0x1E, 0x26, 0x38), 90)
                : new LinearGradientBrush(Color.FromRgb(0xE6, 0xEE, 0xF7), Color.FromRgb(0xCF, 0xDC, 0xEC), 90);
        }

        var dock = BuildShowcasePreview(isDark, accentColor, waveHoverIndex: 2);
        dock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double dw = dock.DesiredSize.Width;
        double dh = dock.DesiredSize.Height;
        double dockLeft = (width - dw) * 0.5;
        double dockTop = height - dh - DockBottomGap;
        Canvas.SetLeft(dock, dockLeft);
        Canvas.SetTop(dock, dockTop);
        root.Children.Add(dock);

        var tooltip = MakeFrostedTooltipContent("Terminal", isDark);
        tooltip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double tw = tooltip.DesiredSize.Width;
        double th = tooltip.DesiredSize.Height;
        double terminalCenterX = dockLeft + 13 + (2 * 46) + 23;
        Canvas.SetLeft(tooltip, terminalCenterX - tw * 0.5);
        Canvas.SetTop(tooltip, dockTop - th - 14);
        root.Children.Add(tooltip);

        var caption = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 4, 9, 4),
            Background = new SolidColorBrush(Color.FromArgb(isDark ? (byte)130 : (byte)180, isDark ? (byte)12 : (byte)255, isDark ? (byte)16 : (byte)255, isDark ? (byte)24 : (byte)255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = "Floating Dock 1:1 close-up (native Windows tray, quick settings, clickable clock, 60ms instant app refresh)",
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(isDark ? Color.FromRgb(0xD8, 0xE0, 0xEC) : Color.FromRgb(0x1E, 0x29, 0x3B))
            }
        };
        Canvas.SetLeft(caption, 16);
        Canvas.SetTop(caption, 14);
        root.Children.Add(caption);

        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath)!);
        using var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None);
        enc.Save(fs);
    }
}
