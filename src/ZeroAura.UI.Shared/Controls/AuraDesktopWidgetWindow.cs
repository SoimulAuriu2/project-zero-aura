using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using ZeroAura.Core.Design;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// Apple-inspired frosted-glass desktop widget host for ZERO AURA (8 widgets):
/// AnalogClock, DigitalClock, SystemStats, Calendar, Battery, FocusTimer, QuickNotes, MediaPlayer.
/// - Pure anti-aliased WPF layered translucent glass + soft DropShadowEffect + specular rim
/// - Zero Win32 SetWindowRgn corner artifacts on Windows 11 26300
/// - Strictly pinned to HWND_BOTTOM via WM_WINDOWPOSCHANGING so ANY opened app stays above widgets
/// - Event-driven occlusion sleep/wake (0% CPU when covered, instant wake on Win+D)
/// - Tactile pointer-down press feedback and 1:1 grab-offset drag.
/// </summary>
public sealed partial class AuraDesktopWidgetWindow : Window
{
    public enum WidgetKind
    {
        AnalogClock,
        DigitalClock,
        SystemStats,
        Calendar,
        Battery,
        FocusTimer,
        QuickNotes,
        MediaPlayer,
        Weather,
        Storage,
        Network,
        Progress,
        Tasks,
        WorldClock,
        Countdown,
        Habits,
        SunMoon,
        Breathe
    }

    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WmWindowPosChanging = 0x0046;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private static readonly IntPtr HwndBottom = new(1);

    private const byte VkMediaNextTrack = 0xB0;
    private const byte VkMediaPrevTrack = 0xB1;
    private const byte VkMediaPlayPause = 0xB3;
    private const uint InputKeyboard = 1;
    private const uint KeyEventFExtendedKey = 0x0001;
    private const uint KeyEventFKeyUp = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct MediaInput { public uint type; public MediaInputUnion U; }

    [StructLayout(LayoutKind.Explicit)]
    private struct MediaInputUnion { [FieldOffset(0)] public MediaKeybdInput ki; [FieldOffset(0)] public MediaMouseInput mi; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MediaKeybdInput { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MediaMouseInput { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, MediaInput[] pInputs, int cbSize);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos { public IntPtr hwnd; public IntPtr hwndInsertAfter; public int x; public int y; public int cx; public int cy; public uint flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx { public uint dwLength; public uint dwMemoryLoad; public ulong ullTotalPhys; public ulong ullAvailPhys; public ulong ullTotalPageFile; public ulong ullAvailPageFile; public ulong ullTotalVirtual; public ulong ullAvailVirtual; public ulong ullAvailExtendedVirtual; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime { public uint Low; public uint High; public ulong ToUInt64() => ((ulong)High << 32) | Low; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus { public byte ACLineStatus; public byte BatteryFlag; public byte BatteryLifePercent; public byte SystemStatusFlag; public int BatteryLifeTime; public int BatteryFullLifeTime; }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus sps);

    private const double FacePadLeft = 18;
    private const double FacePadTop = 14;
    private const double FacePadRight = 18;
    private const double FacePadBottom = 18;

    private readonly WidgetKind _kind;
    private readonly Action<double, double>? _onPositionChanged;
    private readonly Action? _onAddMoreWidgets;
    private readonly Action<WidgetKind>? _onRemoveWidget;
    private readonly Action? _onResetPositions;
    private readonly Action<string>? _onWeatherCityChanged;
    private readonly Action<WidgetKind, double?>? _onOpacityOverrideChanged;
    private readonly Action<WidgetKind, double>? _onScaleChanged;
    private readonly Action<WidgetKind, bool, bool>? _onLockChanged;
    private readonly ScaleTransform _scale = new(1.0, 1.0);
    private readonly FrameworkElement _resizeGrip;
    private Point _savedPosition;
    private bool _locked;
    private bool _resizing;
    private double _resizeStartScale;
    private double _resizeStartReach;
    private readonly DispatcherTimer _timer;
    private readonly WidgetFaceHost _face;
    private HwndSource? _hwndSource;
    private IntPtr _hwnd;
    private bool _dragging;
    private Point _grabOffset;
    private bool _isSleeping;
    private bool _reducedTransparency;
    private double? _opacityOverride;
    private int _lookBehindRequest;
    private double _globalOpacity;
    private string? _lastFontFamily;

    public WidgetKind Kind => _kind;

    public AuraDesktopWidgetWindow(
        WidgetKind kind,
        AuraWidgetConfig cfg,
        Action<double, double>? onPositionChanged = null,
        bool reducedTransparency = false,
        Action? onAddMoreWidgets = null,
        Action<WidgetKind>? onRemoveWidget = null,
        Action? onResetPositions = null,
        Action<string>? onWeatherCityChanged = null,
        Action<WidgetKind, double?>? onOpacityOverrideChanged = null,
        Action<WidgetKind, double>? onScaleChanged = null,
        Action<WidgetKind, bool, bool>? onLockChanged = null)
    {
        _onScaleChanged = onScaleChanged;
        _onLockChanged = onLockChanged;
        _scale.ScaleX = _scale.ScaleY = cfg.GetScale(kind.ToString());
        _locked = cfg.LockedWidgets?.Contains(kind.ToString()) == true;
        _kind = kind;
        _onPositionChanged = onPositionChanged;
        _onAddMoreWidgets = onAddMoreWidgets;
        _onRemoveWidget = onRemoveWidget;
        _onResetPositions = onResetPositions;
        _onWeatherCityChanged = onWeatherCityChanged;
        _onOpacityOverrideChanged = onOpacityOverrideChanged;
        _reducedTransparency = reducedTransparency;
        _globalOpacity = cfg.Opacity;
        _lastFontFamily = cfg.FontFamily;
        if (cfg.WidgetOpacities != null && cfg.WidgetOpacities.TryGetValue(kind.ToString(), out double ov))
        {
            _opacityOverride = Math.Max(0.0, Math.Min(1.0, ov));
        }

        Title = $"Zero Aura Widget - {kind}";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        StayRestored.Keep(this);
        ShowActivated = false;
        Topmost = false;
        SizeToContent = SizeToContent.WidthAndHeight;

        (Left, Top) = GetPosition(cfg, kind);
        _savedPosition = new Point(Left, Top);

        _face = new WidgetFaceHost(kind, cfg.FontFamily, cfg.GetEffectiveOpacity(kind.ToString()), interactive: true, weatherCity: cfg.WeatherCity);
        _face.Root.ContextMenu = BuildWidgetContextMenu();
        _face.Root.MouseLeftButtonDown += OnDragStart;
        _face.Root.MouseMove += OnDragMove;
        _face.Root.MouseLeftButtonUp += OnDragEnd;
        _face.Root.LostMouseCapture += (_, _) => EndDrag();
        _resizeGrip = BuildResizeGrip();
        var sized = new Grid { LayoutTransform = _scale };
        sized.Children.Add(_face.Root);
        sized.Children.Add(_resizeGrip);
        Content = new Border
        {
            Padding = new Thickness(FacePadLeft, FacePadTop, FacePadRight, FacePadBottom),
            Background = Brushes.Transparent,
            Child = sized
        };
        // Windows sends the mouse through fully clear pixels, so a widget without background would lose it
        // on the way to the corner. While the pointer is inside, the whole area gets an invisible fill.
        MouseEnter += (_, _) => { sized.Background = HitFill; ShowGrip(!_locked); };
        MouseLeave += (_, _) => { if (!_resizing) { sized.Background = null; ShowGrip(false); } };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = GetInterval(kind) };
        _face.BatteryIntervalChanged += interval =>
        {
            if (_timer.Interval != interval) _timer.Interval = interval;
        };
        _face.MediaIntervalChanged += interval =>
        {
            if (_timer.Interval != interval) _timer.Interval = interval;
        };
        _timer.Tick += (_, _) => { if (!_isSleeping) _face.TickUpdate(); };
        _face.NeedsTicksChanged += StartOrStopTimer;

        SourceInitialized += OnSourceInitialized;
        WallpaperBehind.Changed += LookBehind;
        Loaded += (_, _) =>
        {
            ApplyThemeStyle(cfg.FontFamily, cfg.Opacity, _reducedTransparency);
            SharpenCachedDial();
            _face.TickUpdate();
            UpdateLayout();
            RestorePosition();
            LookBehind();
            StartOrStopTimer();
        };
        Closed += (_, _) =>
        {
            WallpaperBehind.Changed -= LookBehind;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _timer.Stop();
            _face.Dispose();
            if (_hwnd != IntPtr.Zero) DesktopOcclusionMonitor.Shared.Unregister(_hwnd);
            if (_hwndSource != null) { _hwndSource.RemoveHook(WndProc); _hwndSource = null; }
        };
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            if (_hwnd == IntPtr.Zero) return;

            long ex = GetWindowLongPtr64(_hwnd, GwlExStyle).ToInt64();
            long add = TakesTyping ? WsExToolWindow : (WsExToolWindow | WsExNoActivate);
            SetWindowLongPtr64(_hwnd, GwlExStyle, new IntPtr(ex | add));

            _hwndSource = HwndSource.FromHwnd(_hwnd);
            _hwndSource?.AddHook(WndProc);

            SetWindowPos(_hwnd, HwndBottom, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
            // Here, not in Loaded: Loaded runs first, before there is a handle.
            DesktopOcclusionMonitor.Shared.Register(_hwnd, OnOcclusionChanged);
        }
        catch { }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmWindowPosChanging && lParam != IntPtr.Zero)
        {
            var wp = Marshal.PtrToStructure<WindowPos>(lParam);
            if (wp.hwndInsertAfter != HwndBottom || (wp.flags & SwpNoZOrder) != 0)
            {
                wp.hwndInsertAfter = HwndBottom;
                wp.flags &= ~SwpNoZOrder;
                Marshal.StructureToPtr(wp, lParam, fDeleteOld: false);
            }
        }
        else if (msg == WmMouseActivate && !TakesTyping)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }
        return IntPtr.Zero;
    }

    private void StartOrStopTimer()
    {
        bool run = IsLoaded && !_isSleeping && _face.NeedsTicks;
        if (run != _timer.IsEnabled) _timer.IsEnabled = run;
    }

    private void OnOcclusionChanged(bool occluded)
    {
        // A running focus timer has to finish on time, covered or not.
        if (occluded && _kind != WidgetKind.FocusTimer)
        {
            _isSleeping = true;
            _timer.Stop();
            _face.SetSleeping(true);
        }
        else
        {
            _isSleeping = false;
            _face.SetSleeping(false);
            _face.TickUpdate();
            StartOrStopTimer();
            if (_hwnd != IntPtr.Zero) SetWindowPos(_hwnd, HwndBottom, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }

    public void ApplyThemeStyle(string? fontFamily, double opacity, bool reducedTransparency = false, string? weatherCity = null, double? opacityOverride = null, bool hasOverrideArg = false)
    {
        _lastFontFamily = fontFamily;
        _globalOpacity = opacity;
        if (hasOverrideArg) _opacityOverride = opacityOverride;
        _reducedTransparency = reducedTransparency;
        if (weatherCity != null) _face.SetWeatherCity(weatherCity, refreshNow: false);
        double effective = _opacityOverride.HasValue ? _opacityOverride.Value : _globalOpacity;
        _face.ApplyTheme(fontFamily, effective, reducedTransparency);
        LookBehind();
    }

    /// <summary>Gives the face the wallpaper colors behind it, so its text can stay readable there.</summary>
    private async void LookBehind()
    {
        if (!IsLoaded || _dragging || _resizing) return;
        int request = ++_lookBehindRequest;
        try
        {
            var cells = await WallpaperBehind.CellsAsync(new Rect(Left + FacePadLeft, Top + FacePadTop,
                Math.Max(0, ActualWidth - FacePadLeft - FacePadRight), Math.Max(0, ActualHeight - FacePadTop - FacePadBottom)));
            // Moved or closed meanwhile.
            if (cells == null || request != _lookBehindRequest || !IsLoaded) return;
            _face.SetBehind(cells);
        }
        catch { }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.Desktop) Dispatcher.BeginInvoke(new Action(LookBehind), DispatcherPriority.Background);
    }

    public void ApplyLayout(AuraWidgetConfig cfg)
    {
        SetScale(cfg.GetScale(_kind.ToString()));
        _locked = cfg.LockedWidgets?.Contains(_kind.ToString()) == true;
        if (_locked) ShowGrip(false);
        _resizeGrip.IsHitTestVisible = !_locked;
        var (x, y) = GetPosition(cfg, _kind);
        _savedPosition = new Point(x, y);
        RestorePosition();
    }

    private void SetScale(double scale)
    {
        _scale.ScaleX = _scale.ScaleY = Math.Max(AuraWidgetConfig.MinScale, Math.Min(AuraWidgetConfig.MaxScale, scale));
        SharpenCachedDial();
        UpdateLayout();
    }

    private void SharpenCachedDial() => _face.DialCache.RenderAtScale = VisualTreeHelper.GetDpi(this).DpiScaleX * _scale.ScaleX;

    // Background: WPF has to receive the same display change first.
    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(RestorePosition), DispatcherPriority.Background);

    /// <summary>
    /// Goes to the saved place, or the closest visible one when that monitor is gone. The saved place is not
    /// changed, so the widget goes back when the monitor returns.
    /// </summary>
    private void RestorePosition()
    {
        if (_dragging || _resizing) return;
        MoveOnScreen(_savedPosition.X, _savedPosition.Y);
        LookBehind();
    }

    private void MoveOnScreen(double left, double top)
    {
        double w = ActualWidth - FacePadLeft - FacePadRight;
        double h = ActualHeight - FacePadTop - FacePadBottom;
        if (w > 0 && h > 0)
        {
            Rect face = ScreenAreas.KeepVisible(new Rect(left + FacePadLeft, top + FacePadTop, w, h), ScreenAreas.GetAll().Select(a => a.Bounds).ToList());
            left = face.X - FacePadLeft;
            top = face.Y - FacePadTop;
        }
        Left = left;
        Top = top;
    }

    private static readonly Brush HitFill = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

    // Hides only the arc: the grip itself must stay there for the mouse to find.
    private void ShowGrip(bool show) => ((Border)_resizeGrip).Child.Opacity = show ? 1.0 : 0.0;

    private FrameworkElement BuildResizeGrip()
    {
        var grip = new Border
        {
            Width = 34,
            Height = 34,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = HitFill,
            Cursor = Cursors.SizeNWSE,
            IsHitTestVisible = !_locked,
            ToolTip = "Drag to resize",
            Child = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 13,3 A 10,10 0 0 1 3,13"),
                Stroke = new SolidColorBrush(Color.FromArgb(210, 0x9A, 0xA6, 0xBA)),
                StrokeThickness = 3,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Opacity = 0.0,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 5, 5)
            }
        };
        grip.MouseLeftButtonDown += (_, e) =>
        {
            _resizeStartReach = ResizeReach(e);
            if (_resizeStartReach <= 0) return;
            _resizeStartScale = _scale.ScaleX;
            _resizing = grip.CaptureMouse();
            e.Handled = true;
        };
        grip.MouseMove += (_, e) =>
        {
            if (!_resizing) return;
            double scale = _resizeStartScale * ResizeReach(e) / _resizeStartReach;
            SetScale(Math.Abs(scale - 1.0) < 0.04 ? 1.0 : scale); // easy to find the default size again
        };
        grip.MouseLeftButtonUp += (_, e) => { grip.ReleaseMouseCapture(); e.Handled = true; };
        grip.LostMouseCapture += (_, _) =>
        {
            if (!_resizing) return;
            _resizing = false;
            if (!IsMouseOver) ShowGrip(false);
            CommitScale();
        };
        return grip;
    }

    /// <summary>How far the pointer is from the widget's top-left corner, which stays put while resizing.</summary>
    private double ResizeReach(MouseEventArgs e)
    {
        Point p = e.GetPosition(this);
        return p.X - FacePadLeft + p.Y - FacePadTop;
    }

    private void CommitScale()
    {
        _onScaleChanged?.Invoke(_kind, _scale.ScaleX);
        CommitPosition();
    }

    private void CommitPosition()
    {
        MoveOnScreen(Left, Top);
        _savedPosition = new Point(Left, Top);
        _onPositionChanged?.Invoke(Left, Top);
        LookBehind();
        DesktopOcclusionMonitor.Shared.NotifyLayoutChanged();
    }

    private void SelectLocalOpacityOverride(double? overrideVal)
    {
        _opacityOverride = overrideVal;
        double effective = _opacityOverride.HasValue ? _opacityOverride.Value : _globalOpacity;
        _face.ApplyTheme(_lastFontFamily, effective, _reducedTransparency);
        _onOpacityOverrideChanged?.Invoke(_kind, overrideVal);
    }

    private ContextMenu BuildWidgetContextMenu()
    {
        var menu = new ContextMenu();
        if (_kind > WidgetKind.Progress) AddKindItems(menu);
        if (_kind == WidgetKind.Weather)
        {
            var cityItem = new MenuItem { Header = "Set city..." };
            cityItem.Click += (_, _) => PromptWeatherCity();
            menu.Items.Add(cityItem);
            var refreshItem = new MenuItem { Header = "Refresh weather" };
            refreshItem.Click += (_, _) => _face.RefreshWeather(force: true);
            menu.Items.Add(refreshItem);
            menu.Items.Add(new Separator());
        }

        var bgMenu = new MenuItem { Header = "Background" };
        var presets = new (string Label, double? Val)[]
        {
            ("Use global opacity", null),
            ("Transparent (0%)", 0.0),
            ("Airy glass (35%)", 0.35),
            ("Frosted glass (75%)", 0.75),
            ("Solid glass (95%)", 0.95)
        };
        var bgItems = new List<(MenuItem Item, double? Val)>();
        foreach (var (label, val) in presets)
        {
            var mi = new MenuItem { Header = label, IsCheckable = true };
            double? captured = val;
            mi.Click += (_, _) => SelectLocalOpacityOverride(captured);
            bgMenu.Items.Add(mi);
            bgItems.Add((mi, captured));
        }
        menu.Opened += (_, _) =>
        {
            foreach (var (mi, val) in bgItems)
            {
                mi.IsChecked = (!val.HasValue && !_opacityOverride.HasValue) ||
                               (val.HasValue && _opacityOverride.HasValue && Math.Abs(val.Value - _opacityOverride.Value) < 0.01);
            }
        };
        menu.Items.Add(bgMenu);

        var sizeMenu = new MenuItem { Header = "Size" };
        var sizeItems = new List<(MenuItem Item, double Scale)>();
        foreach (var (label, scale) in new[] { ("Small", 0.8), ("Default", 1.0), ("Large", 1.25), ("Extra large", 1.5) })
        {
            var mi = new MenuItem { Header = label, IsCheckable = true };
            mi.Click += (_, _) => { SetScale(scale); CommitScale(); };
            sizeMenu.Items.Add(mi);
            sizeItems.Add((mi, scale));
        }
        menu.Items.Add(sizeMenu);
        var lockItem = new MenuItem();
        lockItem.Click += (_, _) => _onLockChanged?.Invoke(_kind, !_locked, false);
        var lockAllItem = new MenuItem();
        lockAllItem.Click += (_, _) => _onLockChanged?.Invoke(_kind, !_locked, true);
        menu.Items.Add(new Separator());
        menu.Items.Add(lockItem);
        menu.Items.Add(lockAllItem);
        menu.Opened += (_, _) =>
        {
            sizeMenu.IsEnabled = !_locked;
            foreach (var (mi, scale) in sizeItems) mi.IsChecked = Math.Abs(scale - _scale.ScaleX) < 0.01;
            lockItem.Header = _locked ? "Unlock" : "Lock";
            lockAllItem.Header = _locked ? "Unlock all widgets" : "Lock all widgets";
        };
        menu.Items.Add(new Separator());
        if (_onAddMoreWidgets != null)
        {
            var addItem = new MenuItem { Header = "Add more widgets..." };
            addItem.Click += (_, _) => _onAddMoreWidgets();
            menu.Items.Add(addItem);
        }
        if (_onResetPositions != null)
        {
            var resetItem = new MenuItem { Header = "Reset widget positions" };
            resetItem.Click += (_, _) => _onResetPositions();
            menu.Items.Add(resetItem);
        }
        if (_onRemoveWidget != null)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var remItem = new MenuItem { Header = "Remove this widget" };
            remItem.Click += (_, _) => _onRemoveWidget(_kind);
            menu.Items.Add(remItem);
        }
        return menu;
    }

    private void PromptWeatherCity()
    {
        var box = new TextBox { Text = _face.WeatherCity, FontSize = 13, Padding = new Thickness(8, 5, 8, 5) };
        if (!Ask("Weather city", ("City name (leave empty for auto location):", box))) return;
        string city = (box.Text ?? string.Empty).Trim();
        _face.SetWeatherCity(city, refreshNow: true);
        _onWeatherCityChanged?.Invoke(city);
    }

    private static bool Ask(string title, params (string Label, Control Field)[] fields)
    {
        var dlg = new Window
        {
            Title = title,
            Width = 340,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(0x18, 0x1C, 0x26)),
            Foreground = Brushes.White
        };
        var sp = new StackPanel { Margin = new Thickness(16) };
        foreach (var (label, field) in fields)
        {
            sp.Children.Add(new TextBlock { Text = label, FontSize = 12, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xC6, 0xD0, 0xE0)) });
            field.Margin = new Thickness(0, 0, 0, 12);
            sp.Children.Add(field);
        }
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "Save", Width = 72, Padding = new Thickness(8, 4, 8, 4), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Width = 72, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        ok.Click += (_, _) => dlg.DialogResult = true;
        btnRow.Children.Add(ok); btnRow.Children.Add(cancel);
        sp.Children.Add(btnRow);
        dlg.Content = sp;
        fields[0].Field.Loaded += (_, _) => fields[0].Field.Focus();
        return dlg.ShowDialog() == true;
    }

    private static double GetCornerRadius(WidgetKind kind) => kind == WidgetKind.Battery ? 36.0 : 22.0;

    public static (double X, double Y) GetPosition(AuraWidgetConfig cfg, WidgetKind kind) => kind switch
    {
        WidgetKind.AnalogClock => (cfg.AnalogClockX, cfg.AnalogClockY),
        WidgetKind.DigitalClock => (cfg.ClockX, cfg.ClockY),
        WidgetKind.SystemStats => (cfg.StatsX, cfg.StatsY),
        WidgetKind.Calendar => (cfg.CalendarX, cfg.CalendarY),
        WidgetKind.Battery => (cfg.BatteryX, cfg.BatteryY),
        WidgetKind.FocusTimer => (cfg.FocusTimerX, cfg.FocusTimerY),
        WidgetKind.QuickNotes => (cfg.NotesX, cfg.NotesY),
        WidgetKind.MediaPlayer => (cfg.MediaPlayerX, cfg.MediaPlayerY),
        WidgetKind.Weather => (cfg.WeatherX, cfg.WeatherY),
        WidgetKind.Storage => (cfg.StorageX, cfg.StorageY),
        WidgetKind.Network => (cfg.NetworkX, cfg.NetworkY),
        WidgetKind.Progress => (cfg.ProgressX, cfg.ProgressY),
        _ => cfg.GetPlace(kind.ToString())
    };

    /// <summary>Where each switched-on widget is drawn, without the clear border around its window.</summary>
    public static IEnumerable<(WidgetKind Kind, Rect Face)> ShownFaces(AuraWidgetConfig cfg)
    {
        var all = new (WidgetKind Kind, bool Shown, double W, double H)[]
        {
            (WidgetKind.AnalogClock, cfg.ShowAnalogClock, 192, 192),
            (WidgetKind.DigitalClock, cfg.ShowClock, 178, 204),
            (WidgetKind.SystemStats, cfg.ShowSystemStats, 324, 184),
            (WidgetKind.Calendar, cfg.ShowCalendar, 274, 266),
            (WidgetKind.Battery, cfg.ShowBattery, 226, 72),
            (WidgetKind.FocusTimer, cfg.ShowFocusTimer, 286, 186),
            (WidgetKind.QuickNotes, cfg.ShowNotes, 286, 186),
            (WidgetKind.MediaPlayer, cfg.ShowMediaPlayer, 338, 126),
            (WidgetKind.Weather, cfg.ShowWeather, 226, 122),
            (WidgetKind.Storage, cfg.ShowStorage, 286, 162),
            (WidgetKind.Network, cfg.ShowNetwork, 226, 110),
            (WidgetKind.Progress, cfg.ShowProgress, 286, 162),
            More(WidgetKind.Tasks, 274, 222),
            More(WidgetKind.WorldClock, 250, 158),
            More(WidgetKind.Countdown, 226, 122),
            More(WidgetKind.Habits, 286, 176),
            More(WidgetKind.SunMoon, 286, 160),
            More(WidgetKind.Breathe, 190, 190)
        };
        (WidgetKind, bool, double, double) More(WidgetKind kind, double w, double h) => (kind, cfg.IsShown(kind.ToString()), w, h);
        foreach (var (kind, shown, w, h) in all)
        {
            if (!shown) continue;
            var (x, y) = GetPosition(cfg, kind);
            double scale = cfg.GetScale(kind.ToString());
            yield return (kind, new Rect(x + FacePadLeft, y + FacePadTop, w * scale, h * scale));
        }
    }

    /// <summary>
    /// Moves the shown widgets as one group so a layout made on another screen size keeps its place
    /// (a right-hand column stays on the right, a centered row stays centered) and stays on screen.
    /// </summary>
    public static void FitLayoutToScreen(AuraWidgetConfig cfg, double screenWidth, double screenHeight)
    {
        if (cfg.LayoutWidth <= 0 || cfg.LayoutHeight <= 0 || screenWidth <= 0 || screenHeight <= 0) return;
        // Made on this screen size: keep every place as saved, second monitors included.
        if (cfg.LayoutWidth == screenWidth && cfg.LayoutHeight == screenHeight) return;
        Rect group = Rect.Empty;
        foreach (var (_, face) in ShownFaces(cfg)) group.Union(face);
        if (!group.IsEmpty)
        {
            double dx = GroupShift(group.Left, group.Width, cfg.LayoutWidth, screenWidth);
            double dy = GroupShift(group.Top, group.Height, cfg.LayoutHeight, screenHeight);
            foreach (var (kind, _) in ShownFaces(cfg).ToList())
            {
                var (x, y) = GetPosition(cfg, kind);
                SetPosition(cfg, kind, x + dx, y + dy);
            }
        }
        cfg.LayoutWidth = screenWidth;
        cfg.LayoutHeight = screenHeight;
    }

    private static double GroupShift(double start, double size, double from, double to)
    {
        double free = from - size;
        double share = free > 0 ? Math.Max(0.0, Math.Min(1.0, start / free)) : 0.0;
        return Math.Round(share * Math.Max(0.0, to - size) - start);
    }

    /// <summary>Static faces with sample data, for preset preview images.</summary>
    public static IReadOnlyList<(FrameworkElement Face, Rect Bounds)> BuildPreviewFaces(AuraWidgetConfig cfg, ResourceDictionary themeResources)
    {
        var list = new List<(FrameworkElement, Rect)>();
        if (!cfg.Enabled) return list;
        foreach (var (kind, face) in ShownFaces(cfg))
        {
            using var host = new WidgetFaceHost(kind, cfg.FontFamily, cfg.GetEffectiveOpacity(kind.ToString()), interactive: false, themeResources: themeResources);
            host.SeedDemoData();
            host.TickUpdate();
            list.Add((host.Root, face));
        }
        return list;
    }

    private static TimeSpan GetInterval(WidgetKind kind) => kind switch
    {
        WidgetKind.AnalogClock => TimeSpan.FromSeconds(1),
        WidgetKind.DigitalClock => TimeSpan.FromSeconds(15),
        WidgetKind.SystemStats => TimeSpan.FromSeconds(2),
        WidgetKind.Calendar => TimeSpan.FromMinutes(1),
        WidgetKind.Battery => TimeSpan.FromSeconds(10),
        WidgetKind.FocusTimer => TimeSpan.FromSeconds(1),
        WidgetKind.MediaPlayer => TimeSpan.FromSeconds(1.5),
        WidgetKind.Weather => TimeSpan.FromMinutes(20),
        WidgetKind.Storage => TimeSpan.FromMinutes(1),
        WidgetKind.Network => TimeSpan.FromSeconds(2),
        WidgetKind.Progress => TimeSpan.FromMinutes(1),
        WidgetKind.WorldClock => TimeSpan.FromSeconds(15),
        WidgetKind.Breathe => TimeSpan.FromSeconds(1),
        _ => TimeSpan.FromSeconds(60)
    };

    private void OnDragStart(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep && IsInteractiveChild(dep)) return;
        if (_locked) { e.Handled = true; return; }
        _dragging = true;
        _grabOffset = e.GetPosition(this);
        _face.SetPressed(true);
        _face.Root.CaptureMouse();
        e.Handled = true;
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        Point screenPt = PointToScreen(e.GetPosition(this));
        var dpi = VisualTreeHelper.GetDpi(this);
        double dipX = screenPt.X / dpi.DpiScaleX;
        double dipY = screenPt.Y / dpi.DpiScaleY;

        double maxX = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - ActualWidth - 8;
        double maxY = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - ActualHeight - 8;
        Left = Math.Max(SystemParameters.VirtualScreenLeft + 8, Math.Min(maxX, dipX - _grabOffset.X));
        Top = Math.Max(SystemParameters.VirtualScreenTop + 8, Math.Min(maxY, dipY - _grabOffset.Y));
    }

    private void OnDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        EndDrag();
        e.Handled = true;
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        _face.SetPressed(false);
        _face.Root.ReleaseMouseCapture();
        CommitPosition();
    }

    /// <summary>Drive makers' units would show more than Explorer does, so this counts in 1024s like Windows.</summary>
    public static string FormatBytes(double bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        int u = 0;
        while (Math.Round(bytes) >= 1000 && u < units.Length - 1) { bytes /= 1024.0; u++; }
        return bytes < 10 && u > 0 ? $"{bytes:0.0} {units[u]}" : $"{bytes:0} {units[u]}";
    }

    /// <summary>Starts at KB: background chatter of a few bytes would only make the number flicker.</summary>
    public static string FormatSpeed(double bytesPerSecond) =>
        bytesPerSecond < 1024 ? "0 KB/s" : FormatBytes(bytesPerSecond) + "/s";

    /// <summary>How much of today, this month and this year has passed.</summary>
    public static IReadOnlyList<(string Name, string Value, double Share)> DescribeProgress(DateTime now)
    {
        double day = now.TimeOfDay.TotalDays;
        double month = (now.Day - 1 + day) / DateTime.DaysInMonth(now.Year, now.Month);
        double year = (now.DayOfYear - 1 + day) / (DateTime.IsLeapYear(now.Year) ? 366 : 365);
        string Percent(double share) => $"{Math.Floor(share * 100):0}%";
        return new[] { ("Today", Percent(day), day), (now.ToString("MMMM"), Percent(month), month), (now.Year.ToString(), Percent(year), year) };
    }

    /// <summary>Plugged in is not the same as charging: only flag 8 means charging (255 = unknown).</summary>
    public static (bool Charging, string Subtitle) DescribeBattery(byte acLineStatus, byte batteryFlag, int secondsLeft)
    {
        if (batteryFlag != 255 && (batteryFlag & 8) != 0) return (true, "Charging");
        if (acLineStatus == 1) return (false, "Plugged in");
        return (false, secondsLeft > 0 ? $"{secondsLeft / 3600}h {(secondsLeft % 3600) / 60}m" : "On battery");
    }

    private static bool IsInteractiveChild(DependencyObject dep)
    {
        while (dep != null)
        {
            if (dep is FrameworkElement fe && Equals(fe.Tag, "InteractiveWidgetControl")) return true;
            if (dep is Button or TextBox or System.Windows.Controls.Primitives.ButtonBase or AuraSlidingSegmentedControl) return true;
            dep = VisualTreeHelper.GetParent(dep);
        }
        return false;
    }

    /// <summary>
    /// Renders all the frosted-glass Apple-inspired widgets WITH genuine Gaussian-blurred wallpaper
    /// backdrop slices AND the live Floating Dock capsule over the real 4K wallpaper.
    /// </summary>
    public static void RenderShowcase(string wallpaperPath, string outPath, ResourceDictionary themeResources, string fontFamily)
    {
        const int width = 1600;
        const int height = 900;

        var root = new Canvas { Width = width, Height = height, Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x12, 0x1B)) };
        BitmapSource? wallBmp = null;
        if (File.Exists(wallpaperPath))
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.UriSource = new Uri(wallpaperPath, UriKind.Absolute);
            bi.DecodePixelWidth = width;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            bi.Freeze();
            wallBmp = bi;
            root.Children.Add(new Image { Source = wallBmp, Width = width, Height = height, Stretch = Stretch.UniformToFill });
        }

        // Subtle atmospheric dimming for widget legibility over photography
        root.Children.Add(new Rectangle
        {
            Width = width,
            Height = height,
            Fill = new LinearGradientBrush(Color.FromArgb(40, 8, 12, 20), Color.FromArgb(95, 6, 10, 18), 90)
        });

        var placements = new (WidgetKind Kind, double X, double Y, double W, double H, double Radius)[]
        {
            (WidgetKind.AnalogClock, 45, 34, 192, 192, 96),
            (WidgetKind.DigitalClock, 52, 244, 178, 204, 26),
            (WidgetKind.Battery, 28, 468, 226, 72, 36),
            (WidgetKind.SystemStats, 270, 34, 324, 184, 22),
            (WidgetKind.Calendar, 270, 236, 274, 266, 22),
            (WidgetKind.FocusTimer, 610, 34, 286, 186, 22),
            (WidgetKind.MediaPlayer, 610, 236, 338, 126, 22),
            (WidgetKind.QuickNotes, 610, 378, 286, 186, 22),
            (WidgetKind.Storage, 966, 34, 286, 162, 22),
            (WidgetKind.Progress, 966, 214, 286, 162, 22),
            (WidgetKind.Weather, 966, 394, 226, 122, 22),
            (WidgetKind.Network, 966, 534, 226, 110, 22),
            (WidgetKind.Tasks, 1290, 34, 274, 222, 22),
            (WidgetKind.Habits, 1284, 274, 286, 176, 22),
            (WidgetKind.SunMoon, 1284, 468, 286, 160, 22),
            (WidgetKind.Breathe, 46, 566, 190, 190, 22),
            (WidgetKind.WorldClock, 270, 520, 250, 158, 22),
            (WidgetKind.Countdown, 610, 582, 226, 122, 22)
        };

        var hosts = new List<WidgetFaceHost>();
        foreach (var (kind, x, y, w, h, rad) in placements)
        {
            // Simulated real Windows 11 DWM Acrylic blur directly behind each glass card in showcase
            if (wallBmp != null && kind != WidgetKind.AnalogClock)
            {
                var blurBg = new Image
                {
                    Source = wallBmp,
                    Width = width,
                    Height = height,
                    Stretch = Stretch.UniformToFill,
                    Effect = new BlurEffect { Radius = 34, RenderingBias = RenderingBias.Quality },
                    Margin = new Thickness(-x, -y, 0, 0)
                };
                var clipHost = new Border
                {
                    Width = w,
                    Height = h,
                    CornerRadius = new CornerRadius(rad),
                    Clip = new RectangleGeometry(new Rect(0, 0, w, h), rad, rad),
                    Child = blurBg
                };
                Canvas.SetLeft(clipHost, x);
                Canvas.SetTop(clipHost, y);
                root.Children.Add(clipHost);
            }

            var host = new WidgetFaceHost(kind, fontFamily, 0.72, interactive: false, themeResources: themeResources);
            host.SeedDemoData();
            host.TickUpdate();
            Canvas.SetLeft(host.Root, x);
            Canvas.SetTop(host.Root, y);
            root.Children.Add(host.Root);
            hosts.Add(host);
        }

        // Live Floating Dock preview centered at bottom over blurred 4K photo
        Color accentColor = themeResources.Contains("AuraAccentColor") && themeResources["AuraAccentColor"] is Color ac ? ac : Color.FromRgb(0x82, 0xAC, 0xD9);
        var dockPreview = AuraFloatingDockWindow.BuildShowcasePreview(isDark: true, accentColor);
        dockPreview.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double dockW = dockPreview.DesiredSize.Width;
        double dockH = dockPreview.DesiredSize.Height;
        Canvas.SetLeft(dockPreview, (width - dockW) * 0.5);
        Canvas.SetTop(dockPreview, height - dockH - 18);
        root.Children.Add(dockPreview);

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

        foreach (var h in hosts) h.Dispose();
    }

    private static LinearGradientBrush MakeGlassRimBrush(bool isDark)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        if (isDark)
        {
            b.GradientStops.Add(new GradientStop(Color.FromArgb(88, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(28, 255, 255, 255), 0.35));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(12, 255, 255, 255), 1.0));
        }
        else
        {
            b.GradientStops.Add(new GradientStop(Color.FromArgb(190, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(60, 155, 170, 190), 1.0));
        }
        b.Freeze();
        return b;
    }

    private sealed partial class WidgetFaceHost : IDisposable
    {
        private readonly WidgetKind _kind;
        private readonly ResourceDictionary? _resOverride;
        private readonly bool _interactive;
        private readonly ScaleTransform _pressScale = new(1, 1);
        private bool _sleeping;
        private bool _reducedTrans;
        private string _fontFamily;
        private double _opacity;

        public FrameworkElement Root { get; }

        private Color _surfaceColor;
        private Color _accentColor;
        private Color _inkPrimary;
        private Color _inkSecondary;
        private bool _isDark;

        private System.Windows.Shapes.Path? _analogDial;
        private Rectangle? _hourHand;
        private Rectangle? _minHand;
        private RotateTransform? _hourRot;
        private RotateTransform? _minRot;
        private RotateTransform? _secRot;
        private Border? _secPill;

        private Border? _cardBorder;
        private Border? _cardBevel;
        private TextBlock? _digHour;
        private TextBlock? _digMin;
        private TextBlock? _digDate;
        private Border? _digDatePill;
        private int _lastDigMinute = -1;
        private int _lastDigDay = -1;

        private TextBlock? _cpuText;
        private TextBlock? _gpuText;
        private TextBlock? _ramText;
        private TextBlock? _ramSubText;
        private System.Windows.Shapes.Path? _cpuRing;
        private System.Windows.Shapes.Path? _gpuRing;
        private System.Windows.Shapes.Path? _ramRing;
        private System.Windows.Shapes.Path? _cpuTrack;
        private System.Windows.Shapes.Path? _gpuTrack;
        private System.Windows.Shapes.Path? _ramTrack;
        private System.Windows.Shapes.Path? _sparkLine;
        private System.Windows.Shapes.Path? _sparkFill;
        private readonly List<double> _cpuHistory = new();
        private readonly Lazy<WindowsGpuUsageReader> _gpuReader = new();
        private int _gpuTurn;
        private string? _batteryState;
        private double _lastGpuPct;
        private int _lastCpuRounded = -1;
        private int _lastGpuRounded = -1;
        private uint _lastRamPct = uint.MaxValue;
        private bool _gpuSampleInFlight;
        private ulong _prevIdle, _prevKernel, _prevUser;

        private TextBlock? _weatherTemp;
        private TextBlock? _weatherCond;
        private TextBlock? _weatherCityLine;
        private Viewbox? _weatherIconHost;
        private string _weatherCity = string.Empty;
        private bool _weatherFetchInFlight;
        private bool _demoWeather;
        public string WeatherCity => _weatherCity;
        public event Action<TimeSpan>? BatteryIntervalChanged;
        public event Action<TimeSpan>? MediaIntervalChanged;
        private int _mediaIdleTickCount;

        private TextBlock? _calMonth;
        private TextBlock? _calYear;
        private Border? _calYearBadge;
        private Grid? _calGrid;
        private int _calRenderedDay = -1;

        private System.Windows.Shapes.Path? _batWave;
        private TextBlock? _batPct;
        private TextBlock? _batSub;
        private double _wavePhase;
        private int _demoBatteryPct = -1;
        private Color _lastWaveColor;
        private bool _lastWaveHasBattery;
        private SolidColorBrush? _lastWaveFillBrush;
        private static readonly DropShadowEffect SharedLegibilityShadow = CreateSharedLegibilityShadow(false);
        private static readonly DropShadowEffect SharedLegibilityGlow = CreateSharedLegibilityShadow(true);
        // Colors set while building the face; they have to follow a later change too.
        private readonly List<Action> _recolor = new();
        private IReadOnlyList<AuraRgb> _behind = Array.Empty<AuraRgb>();
        private bool _otherInk;
        private double _glass;
        private bool _onWallpaper;
        private DropShadowEffect? _digitShadow;
        private string _weatherIconKind = "PartlyCloudy";
        private static readonly SolidColorBrush DarkBtnInkBrush = CreateStaticFrozenBrush(Color.FromRgb(0x0E, 0x12, 0x1A));

        private static SolidColorBrush CreateStaticFrozenBrush(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static DropShadowEffect CreateSharedLegibilityShadow(bool forDarkText)
        {
            var eff = new DropShadowEffect
            {
                Color = forDarkText ? Colors.White : Colors.Black,
                BlurRadius = 6,
                ShadowDepth = forDarkText ? 0 : 1.5,
                Direction = 270,
                Opacity = 0.65,
                RenderingBias = RenderingBias.Performance
            };
            eff.Freeze();
            return eff;
        }

        private string _timerMode = "Pomodoro";
        private bool _timerRunning;
        private int _timerSeconds = 25 * 60;
        private int _stopwatchSeconds;
        private DateTime _timerMarkUtc; // While running: the countdown's end time, or the stopwatch's start time.
        private TextBlock? _timerDisplay;
        private TextBlock? _timerLabel;
        private Button? _timerToggleBtn;
        private AuraSlidingSegmentedControl? _timerSeg;

        private TextBlock? _mediaTitle;
        private TextBlock? _mediaArtist;
        private TextBlock? _mediaSource;
        private Ellipse? _mediaLiveDot;
        private Border? _mediaArtTile;
        private Image? _mediaArtImage;
        private System.Windows.Shapes.Path? _mediaArtGlyph;
        private Grid? _mediaProgressRow;
        private Border? _mediaProgressTrack;
        private Border? _mediaProgressFill;
        private TextBlock? _mediaElapsedText;
        private TextBlock? _mediaDurationText;
        private System.Windows.Shapes.Path? _mediaPlayIcon;
        private Border? _mediaPrevBtn;
        private Border? _mediaPlayBtn;
        private Border? _mediaNextBtn;
        private int _mediaQueryInFlight;
        private bool _mediaIsPlaying;
        private bool _demoMedia;
        private string? _lastMediaTrackKey;
        private byte[]? _artBytes;
        private DateTime _mediaLastPollUtc;
        private TimeSpan _mediaLastPos;
        private TimeSpan _mediaLastDur;

        private TextBox? _notesBox;
        private DispatcherTimer? _notesSaveTimer;
        private bool _notesDirty;

        public WidgetFaceHost(WidgetKind kind, string? fontFamily, double opacity, bool interactive, ResourceDictionary? themeResources = null, string? weatherCity = null)
        {
            _kind = kind;
            _interactive = interactive;
            _resOverride = themeResources;
            _fontFamily = string.IsNullOrWhiteSpace(fontFamily) ? "Segoe UI Variable Display, Segoe UI" : fontFamily!;
            _opacity = Math.Max(0.0, Math.Min(1.0, opacity));
            _weatherCity = (weatherCity ?? string.Empty).Trim();

            ResolvePalette();
            var face = BuildFace();
            if (_cardBorder != null)
            {
                var layer = new Grid { Width = _cardBorder.Width, Height = _cardBorder.Height };
                layer.Children.Add(face);
                _cardBevel = new Border
                {
                    CornerRadius = new CornerRadius(Math.Max(0, _cardBorder.CornerRadius.TopLeft - 1.0)),
                    Margin = new Thickness(1),
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    BorderBrush = MakeInnerBevelBrush(_isDark),
                    IsHitTestVisible = false
                };
                layer.Children.Add(_cardBevel);
                Root = layer;
            }
            else
            {
                Root = face;
            }
            Root.RenderTransformOrigin = new Point(0.5, 0.5);
            Root.RenderTransform = _pressScale;
            ApplyTheme(_fontFamily, _opacity, false);
        }

        public void SetSleeping(bool sleeping)
        {
            _sleeping = sleeping;
            if (sleeping) StopBreathing("Breathe");
        }

        public void SetPressed(bool pressed)
        {
            if (AuraMotion.ShouldReduceMotion) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            double target = pressed ? 0.985 : 1.0;
            _pressScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(pressed ? 85 : 160)) { EasingFunction = ease });
            _pressScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(pressed ? 85 : 160)) { EasingFunction = ease });
        }

        public void SeedDemoData()
        {
            if (_kind == WidgetKind.SystemStats)
            {
                _cpuHistory.Clear();
                _cpuHistory.AddRange(new double[] { 18, 22, 19, 28, 36, 31, 27, 42, 39, 34, 29, 33, 45, 41, 38, 35, 32, 37, 34, 28, 31, 29, 34, 32 });
                _lastGpuPct = 19;
                UpdateStatsVisuals(28, 19, 54, 17.3);
            }
            else if (_kind == WidgetKind.Battery) _demoBatteryPct = 82;
            else if (_kind == WidgetKind.QuickNotes && _notesBox != null)
                _notesBox.Text = "- Finish the project outline\n- Call the studio at 3\n- Book train tickets";
            else if (_kind == WidgetKind.FocusTimer) { _timerMode = "Pomodoro"; _timerSeconds = 24 * 60 + 18; }
            else if (_kind == WidgetKind.MediaPlayer) { _demoMedia = true; }
            else if (_kind == WidgetKind.Weather) { _demoWeather = true; }
            else if (_kind == WidgetKind.Storage) ShowBars(new[] { ("Windows (C:)", "212 GB free", 0.56), ("Games (D:)", "1.1 TB free", 0.41), ("Media (E:)", "340 GB free", 0.82) });
            else if (_kind == WidgetKind.Network) ShowSpeeds(18_400_000, 2_100_000);
        }

        private void ResolvePalette()
        {
            Color GetColor(string key, Color fallback)
            {
                object? obj = _resOverride != null && _resOverride.Contains(key)
                    ? _resOverride[key]
                    : Application.Current?.TryFindResource(key);
                if (obj is Color c) return c;
                if (obj is SolidColorBrush sb) return sb.Color;
                return fallback;
            }
            _surfaceColor = GetColor("AuraSurfaceColor", Color.FromRgb(0x16, 0x1A, 0x24));
            _accentColor = GetColor("AuraAccentColor", Color.FromRgb(0x82, 0xAC, 0xD9));
            _inkPrimary = GetColor("AuraInkPrimaryColor", Color.FromRgb(0xF5, 0xF7, 0xFB));
            _inkSecondary = GetColor("AuraInkSecondaryColor", Color.FromRgb(0xB4, 0xBE, 0xCE));
            _isDark = (0.299 * _surfaceColor.R + 0.587 * _surfaceColor.G + 0.114 * _surfaceColor.B) / 255.0 < 0.5;
            SuitWhatIsBehind();
        }

        /// <summary>
        /// With little or no glass the wallpaper decides whether text can be read, not the theme: light text over a bright
        /// sky, or dark text over a night photo, takes the look of the other theme.
        /// </summary>
        private void SuitWhatIsBehind()
        {
            _otherInk = false;
            _glass = _opacity;
            _onWallpaper = !_reducedTrans && _opacity <= 0.18;
            if (_behind.Count > 0 && !_reducedTrans) SwapInkIfNeeded();
            if (!_onWallpaper && !_otherInk) return;
            // Grey labels need glass behind them; straight on a photo they fade away.
            if (_onWallpaper) _inkSecondary = MixColor(_inkSecondary, _inkPrimary, 0.7);
            if (_onWallpaper && _behind.Count > 0)
            {
                // A clear widget still gets a little glass: as much as its text needs here, never none.
                double need = _behind.Max(b => ContrastMath.TintForContrast(b, Rgb(_surfaceColor), Rgb(_inkPrimary), 4.5));
                _glass = Math.Max(0.42, Math.Min(0.75, need / 0.84));
            }
            _accentColor = StandOut(_accentColor);
        }

        private void SwapInkIfNeeded()
        {
            Color ink = _isDark ? Color.FromRgb(0x1B, 0x1D, 0x22) : Color.FromRgb(0xF5, 0xF7, 0xFB);
            var glass = new AuraRgb((byte)Math.Round(_opacity * 215), _surfaceColor.R, _surfaceColor.G, _surfaceColor.B);
            if (!ContrastMath.OtherInkReadsBetter(_behind, glass, Rgb(_inkPrimary), Rgb(ink))) return;

            _otherInk = true;
            _isDark = !_isDark;
            _inkPrimary = ink;
            _inkSecondary = _isDark ? Color.FromRgb(0xD3, 0xDA, 0xE6) : Color.FromRgb(0x33, 0x39, 0x44);
            _surfaceColor = _isDark ? Color.FromRgb(0x16, 0x1A, 0x24) : Color.FromRgb(0xF6, 0xF8, 0xFB);
        }

        /// <summary>The color itself, unless it would get lost on the wallpaper.</summary>
        private Color StandOut(Color c, double ratio = 4.5)
        {
            if (_behind.Count == 0 || (!_onWallpaper && !_otherInk)) return c;
            var average = new AuraRgb(255, (byte)_behind.Average(b => b.R), (byte)_behind.Average(b => b.G), (byte)_behind.Average(b => b.B));
            average = ContrastMath.Over(average, new AuraRgb((byte)Math.Round(_glass * 215), _surfaceColor.R, _surfaceColor.G, _surfaceColor.B));
            AuraRgb seen = ContrastMath.StandOut(Rgb(c), Rgb(_inkPrimary), average, ratio);
            return Color.FromRgb(seen.R, seen.G, seen.B);
        }

        private static AuraRgb Rgb(Color c) => new(c.A, c.R, c.G, c.B);

        public void SetBehind(IReadOnlyList<AuraRgb> cells)
        {
            if (_behind.SequenceEqual(cells)) return;
            _behind = cells;
            ApplyTheme(null, _opacity, _reducedTrans);
        }

        private static SolidColorBrush FrozenBrush(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private Brush GlassFill()
        {
            if (_glass <= 0.01) return Brushes.Transparent;
            if (_reducedTrans) return FrozenBrush(Color.FromArgb(244, _surfaceColor.R, _surfaceColor.G, _surfaceColor.B));

            double clamped = Math.Max(0.0, Math.Min(1.0, _glass));
            byte topA = (byte)Math.Round(clamped * (_isDark ? 224 : 234));
            byte botA = (byte)Math.Round(clamped * (_isDark ? 206 : 220));
            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            if (_isDark)
            {
                grad.GradientStops.Add(new GradientStop(Color.FromArgb(topA, (byte)Math.Min(255, _surfaceColor.R + 12), (byte)Math.Min(255, _surfaceColor.G + 14), (byte)Math.Min(255, _surfaceColor.B + 18)), 0.0));
                grad.GradientStops.Add(new GradientStop(Color.FromArgb(botA, (byte)Math.Max(0, _surfaceColor.R - 5), (byte)Math.Max(0, _surfaceColor.G - 5), (byte)Math.Max(0, _surfaceColor.B - 5)), 1.0));
            }
            else
            {
                grad.GradientStops.Add(new GradientStop(Color.FromArgb(topA, 255, 255, 255), 0.0));
                grad.GradientStops.Add(new GradientStop(Color.FromArgb(botA, 240, 244, 250), 1.0));
            }
            grad.Freeze();
            return grad;
        }

        private static Brush MakeInnerBevelBrush(bool isDark, double opacityFactor = 1.0)
        {
            if (opacityFactor <= 0.01) return Brushes.Transparent;
            byte a = (byte)Math.Round((isDark ? 34.0 : 155.0) * Math.Max(0.0, Math.Min(1.0, opacityFactor)));
            return FrozenBrush(Color.FromArgb(a, 255, 255, 255));
        }

        private static DropShadowEffect? MakeCardShadow(bool isDark, double opacityFactor = 1.0)
        {
            if (opacityFactor <= 0.01) return null;
            var eff = new DropShadowEffect
            {
                Color = isDark ? Colors.Black : Color.FromRgb(0x18, 0x22, 0x35),
                BlurRadius = 18,
                ShadowDepth = 4,
                Direction = 270,
                Opacity = (isDark ? 0.40 : 0.15) * Math.Max(0.0, Math.Min(1.0, opacityFactor)),
                RenderingBias = RenderingBias.Performance
            };
            eff.Freeze();
            return eff;
        }

        private Border MakeGlassCard(double width, double height, double radius, Thickness pad) => new()
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(radius),
            Padding = pad,
            BorderThickness = new Thickness(1),
            Background = GlassFill(),
            BorderBrush = MakeGlassRimBrush(_isDark),
            Effect = _interactive ? MakeCardShadow(_isDark) : null,
            Cursor = Cursors.SizeAll
        };

        private FrameworkElement BuildFace() => _kind switch
        {
            WidgetKind.AnalogClock => BuildAnalogClock(),
            WidgetKind.DigitalClock => BuildDigitalClock(),
            WidgetKind.SystemStats => BuildSystemStats(),
            WidgetKind.Calendar => BuildCalendar(),
            WidgetKind.Battery => BuildBattery(),
            WidgetKind.FocusTimer => BuildFocusTimer(),
            WidgetKind.QuickNotes => BuildQuickNotes(),
            WidgetKind.MediaPlayer => BuildMediaPlayer(),
            WidgetKind.Weather => BuildWeather(),
            WidgetKind.Storage => BuildBars("Storage"),
            WidgetKind.Network => BuildNetwork(),
            WidgetKind.Progress => BuildBars("Time progress"),
            WidgetKind.Tasks => BuildTasks(),
            WidgetKind.WorldClock => BuildWorldClock(),
            WidgetKind.Countdown => BuildCountdown(),
            WidgetKind.Habits => BuildHabits(),
            WidgetKind.SunMoon => BuildSunMoon(),
            WidgetKind.Breathe => BuildBreathe(),
            _ => BuildDigitalClock()
        };

        public BitmapCache DialCache { get; } = new();

        private FrameworkElement BuildAnalogClock()
        {
            const double size = 192;
            var grid = new Grid { Width = size, Height = size, Cursor = Cursors.SizeAll };
            _analogDial = new System.Windows.Shapes.Path
            {
                Data = BuildScallopGeometry(size / 2, size / 2, size * 0.455, size * 0.015, 12, 240),
                StrokeThickness = 1.2
            };
            // The dial and its shadow stay the same while the hands move, so they are drawn once and reused.
            grid.Children.Add(new Grid { CacheMode = _interactive ? DialCache : null, Children = { _analogDial } });

            for (int i = 0; i < 4; i++)
            {
                double a = i * Math.PI / 2.0;
                var dot = new Ellipse { Width = 4.2, Height = 4.2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(size / 2 + Math.Sin(a) * size * 0.365 - 2.1, size / 2 - Math.Cos(a) * size * 0.365 - 2.1, 0, 0) };
                grid.Children.Add(dot);
                _recolor.Add(() => dot.Fill = FrozenBrush(Color.FromArgb(130, _inkPrimary.R, _inkPrimary.G, _inkPrimary.B)));
            }

            _hourRot = new RotateTransform(0);
            _hourHand = new Rectangle { Width = 13, Height = 46, RadiusX = 6.5, RadiusY = 6.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -33, 0, 0), RenderTransformOrigin = new Point(0.5, 39.5 / 46.0), RenderTransform = _hourRot };
            grid.Children.Add(_hourHand);

            _minRot = new RotateTransform(0);
            _minHand = new Rectangle { Width = 12, Height = 68, RadiusX = 6, RadiusY = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -54, 0, 0), RenderTransformOrigin = new Point(0.5, 62.0 / 68.0), RenderTransform = _minRot };
            grid.Children.Add(_minHand);

            _secRot = new RotateTransform(0);
            var secCarrier = new Grid { Width = size, Height = size, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _secRot };
            _secPill = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 22, 0, 0) };
            secCarrier.Children.Add(_secPill);
            grid.Children.Add(secCarrier);
            grid.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = new SolidColorBrush(_surfaceColor), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            return grid;
        }

        private FrameworkElement BuildDigitalClock()
        {
            // Serpantinum ClockFaceMaterial-inspired vertical stacked layout:
            // bold HH over vibrant accent mm with a crisp bold cool-toned date pill underneath.
            _cardBorder = MakeGlassCard(178, 204, 26, new Thickness(16, 16, 16, 14));
            var stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var digitShadow = _digitShadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 10,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.28,
                RenderingBias = RenderingBias.Performance
            };
            digitShadow.Freeze();

            _digHour = new TextBlock
            {
                FontSize = 62,
                FontWeight = FontWeights.Black,
                Text = DateTime.Now.ToString("HH"),
                LineHeight = 56,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                HorizontalAlignment = HorizontalAlignment.Center,
                Effect = digitShadow
            };
            Typography.SetNumeralAlignment(_digHour, FontNumeralAlignment.Tabular);

            _digMin = new TextBlock
            {
                FontSize = 62,
                FontWeight = FontWeights.Black,
                Text = DateTime.Now.ToString("mm"),
                LineHeight = 56,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Margin = new Thickness(0, -2, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Effect = digitShadow
            };
            Typography.SetNumeralAlignment(_digMin, FontNumeralAlignment.Tabular);

            _digDate = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Text = DateTime.Now.ToString("ddd, MMM d"),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _digDatePill = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 4, 12, 4),
                Margin = new Thickness(0, 12, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = _digDate
            };

            stack.Children.Add(_digHour);
            stack.Children.Add(_digMin);
            stack.Children.Add(_digDatePill);
            _cardBorder.Child = stack;
            return _cardBorder;
        }

        private FrameworkElement BuildSystemStats()
        {
            _cardBorder = MakeGlassCard(324, 184, 22, new Thickness(16, 16, 16, 14));
            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var ringsRow = new Grid();
            ringsRow.ColumnDefinitions.Add(new ColumnDefinition());
            ringsRow.ColumnDefinitions.Add(new ColumnDefinition());
            ringsRow.ColumnDefinitions.Add(new ColumnDefinition());
            var cpuBox = MakeRingBox("CPU", out _cpuTrack, out _cpuRing, out _cpuText, out _);
            var gpuBox = MakeRingBox("GPU", out _gpuTrack, out _gpuRing, out _gpuText, out _);
            var ramBox = MakeRingBox("RAM", out _ramTrack, out _ramRing, out _ramText, out _ramSubText);
            Grid.SetColumn(cpuBox, 0); Grid.SetColumn(gpuBox, 1); Grid.SetColumn(ramBox, 2);
            ringsRow.Children.Add(cpuBox); ringsRow.Children.Add(gpuBox); ringsRow.Children.Add(ramBox);
            layout.Children.Add(ringsRow);

            var sparkHost = new Grid { Margin = new Thickness(2, 16, 2, 0), Height = 54, ClipToBounds = true };
            _sparkFill = new System.Windows.Shapes.Path();
            _sparkLine = new System.Windows.Shapes.Path { StrokeThickness = 2.0, StrokeLineJoin = PenLineJoin.Round };
            sparkHost.Children.Add(_sparkFill);
            sparkHost.Children.Add(_sparkLine);
            Grid.SetRow(sparkHost, 1);
            layout.Children.Add(sparkHost);
            _cardBorder.Child = layout;
            return _cardBorder;
        }

        private FrameworkElement BuildWeather()
        {
            _cardBorder = MakeGlassCard(226, 122, 22, new Thickness(18, 14, 18, 14));
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _weatherTemp = new TextBlock { Text = "--°", FontSize = 40, FontWeight = FontWeights.Light, LineHeight = 40, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            Typography.SetNumeralAlignment(_weatherTemp, FontNumeralAlignment.Tabular);
            _weatherCond = new TextBlock { Text = "Loading...", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(1, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            _weatherCityLine = new TextBlock { Text = string.IsNullOrEmpty(_weatherCity) ? "Auto location" : _weatherCity, FontSize = 11, Margin = new Thickness(1, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            left.Children.Add(_weatherTemp);
            left.Children.Add(_weatherCond);
            left.Children.Add(_weatherCityLine);
            layout.Children.Add(left);

            _weatherIconHost = new Viewbox { Width = 44, Height = 44, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            _weatherIconHost.Child = BuildWeatherIcon("PartlyCloudy");
            Grid.SetColumn(_weatherIconHost, 1);
            layout.Children.Add(_weatherIconHost);

            _cardBorder.Child = layout;
            return _cardBorder;
        }

        private FrameworkElement BuildWeatherIcon(string kind)
        {
            var c = new Canvas { Width = 36, Height = 36 };
            var sunBrush = FrozenBrush(Color.FromRgb(0xF6, 0xC6, 0x5B));
            var cloudBrush = FrozenBrush(Color.FromArgb(230, _inkPrimary.R, _inkPrimary.G, _inkPrimary.B));
            var rainBrush = FrozenBrush(_accentColor);

            switch (kind)
            {
                case "Clear":
                    c.Children.Add(new Ellipse { Width = 18, Height = 18, Fill = sunBrush, Margin = new Thickness(9, 9, 0, 0) });
                    break;
                case "ClearNight":
                    c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 22,6 A 12,12 0 1 0 30,24 A 9.5,9.5 0 1 1 22,6 Z"), Fill = FrozenBrush(MixColor(_accentColor, Colors.White, 0.35)) });
                    break;
                case "PartlyCloudy":
                    c.Children.Add(new Ellipse { Width = 13, Height = 13, Fill = sunBrush, Margin = new Thickness(18, 6, 0, 0) });
                    c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 9,26 H 26 A 5,5 0 0 0 26,16 A 7,7 0 0 0 13,13 A 5.5,5.5 0 0 0 9,26 Z"), Fill = cloudBrush });
                    break;
                case "Rain":
                    c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 9,22 H 26 A 5,5 0 0 0 26,12 A 7,7 0 0 0 13,9 A 5.5,5.5 0 0 0 9,22 Z"), Fill = cloudBrush });
                    c.Children.Add(new Line { X1 = 12, Y1 = 25, X2 = 10, Y2 = 30, Stroke = rainBrush, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                    c.Children.Add(new Line { X1 = 19, Y1 = 25, X2 = 17, Y2 = 30, Stroke = rainBrush, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                    c.Children.Add(new Line { X1 = 26, Y1 = 25, X2 = 24, Y2 = 30, Stroke = rainBrush, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                    break;
                case "Snow":
                    c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 9,22 H 26 A 5,5 0 0 0 26,12 A 7,7 0 0 0 13,9 A 5.5,5.5 0 0 0 9,22 Z"), Fill = cloudBrush });
                    c.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = FrozenBrush(Colors.White), Margin = new Thickness(10, 26, 0, 0) });
                    c.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = FrozenBrush(Colors.White), Margin = new Thickness(17, 28, 0, 0) });
                    c.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = FrozenBrush(Colors.White), Margin = new Thickness(24, 26, 0, 0) });
                    break;
                case "Storm":
                    c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 9,21 H 26 A 5,5 0 0 0 26,11 A 7,7 0 0 0 13,8 A 5.5,5.5 0 0 0 9,21 Z"), Fill = cloudBrush });
                    c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 19,21 L 14,27 H 18 L 16,33 L 23,25 H 19 Z"), Fill = sunBrush });
                    break;
                case "Fog":
                    c.Children.Add(new Line { X1 = 6, Y1 = 14, X2 = 30, Y2 = 14, Stroke = cloudBrush, StrokeThickness = 2.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                    c.Children.Add(new Line { X1 = 9, Y1 = 20, X2 = 28, Y2 = 20, Stroke = cloudBrush, StrokeThickness = 2.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                    c.Children.Add(new Line { X1 = 6, Y1 = 26, X2 = 25, Y2 = 26, Stroke = cloudBrush, StrokeThickness = 2.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                    break;
                default:
                    c.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 9,26 H 26 A 5,5 0 0 0 26,16 A 7,7 0 0 0 13,13 A 5.5,5.5 0 0 0 9,26 Z"), Fill = cloudBrush });
                    break;
            }
            return c;
        }

        private FrameworkElement MakeRingBox(string label, out System.Windows.Shapes.Path track, out System.Windows.Shapes.Path arc, out TextBlock valueText, out TextBlock? subText)
        {
            var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var ring = new Grid { Width = 52, Height = 52, Margin = new Thickness(0, 0, 7, 0) };
            track = new System.Windows.Shapes.Path { Data = BuildArcGeometry(26, 26, 21, 0, 359.5), StrokeThickness = 4.5 };
            arc = new System.Windows.Shapes.Path { StrokeThickness = 4.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            valueText = new TextBlock { Text = "0%", FontSize = 11.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Typography.SetNumeralAlignment(valueText, FontNumeralAlignment.Tabular);
            ring.Children.Add(track); ring.Children.Add(arc); ring.Children.Add(valueText);

            var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = new TextBlock { Text = label, FontSize = 10, FontWeight = FontWeights.SemiBold };
            meta.Children.Add(name);
            subText = new TextBlock { Text = label == "CPU" ? "load" : label == "GPU" ? "3D" : "used", FontSize = 10.5, FontWeight = FontWeights.Medium };
            meta.Children.Add(subText);
            var sub = subText;
            _recolor.Add(() => { name.Foreground = FrozenBrush(_inkSecondary); sub.Foreground = FrozenBrush(_inkPrimary); });
            stack.Children.Add(ring); stack.Children.Add(meta);
            return stack;
        }

        private FrameworkElement BuildCalendar()
        {
            _cardBorder = MakeGlassCard(274, 266, 22, new Thickness(18, 16, 18, 16));
            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            _calMonth = new TextBlock { FontSize = 19, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            _calYear = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold };
            _calYearBadge = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Child = _calYear };
            header.Children.Add(_calMonth); header.Children.Add(_calYearBadge);
            layout.Children.Add(header);

            var dowRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            string[] days = ["M", "T", "W", "T", "F", "S", "S"];
            for (int i = 0; i < 7; i++)
            {
                dowRow.ColumnDefinitions.Add(new ColumnDefinition());
                var tb = new TextBlock { Text = days[i], FontSize = 10.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
                _recolor.Add(() => tb.Foreground = FrozenBrush(Color.FromArgb(_onWallpaper || _otherInk ? (byte)230 : (byte)160, _inkSecondary.R, _inkSecondary.G, _inkSecondary.B)));
                Grid.SetColumn(tb, i); dowRow.Children.Add(tb);
            }
            Grid.SetRow(dowRow, 1); layout.Children.Add(dowRow);

            _calGrid = new Grid(); Grid.SetRow(_calGrid, 2); layout.Children.Add(_calGrid);
            _cardBorder.Child = layout;
            return _cardBorder;
        }

        private FrameworkElement BuildBattery()
        {
            _cardBorder = MakeGlassCard(226, 72, 36, new Thickness(0));
            _cardBorder.ClipToBounds = true;
            var grid = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, 226, 72), 36, 36) };
            _batWave = new System.Windows.Shapes.Path();
            grid.Children.Add(_batWave);
            var textRow = new Grid { Margin = new Thickness(22, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center };
            _batPct = new TextBlock { FontSize = 24, FontWeight = FontWeights.Light, VerticalAlignment = VerticalAlignment.Center };
            Typography.SetNumeralAlignment(_batPct, FontNumeralAlignment.Tabular);
            _batSub = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            textRow.Children.Add(_batPct); textRow.Children.Add(_batSub);
            grid.Children.Add(textRow);
            _cardBorder.Child = grid;
            return _cardBorder;
        }

        private FrameworkElement BuildFocusTimer()
        {
            _cardBorder = MakeGlassCard(286, 186, 22, new Thickness(18, 14, 18, 16));
            var stack = new StackPanel();

            _timerSeg = new AuraSlidingSegmentedControl
            {
                OptionLabels = "Timer,Stopwatch,Pomodoro",
                OptionValues = "Timer,Stopwatch,Pomodoro",
                SelectedValue = _timerMode,
                ItemPadding = new Thickness(10, 5, 10, 5),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _timerSeg.SelectionChanged += val => { _timerMode = val; ResetTimer(); };
            stack.Children.Add(_timerSeg);
            // It normally takes the app theme's colors; over a wallpaper it has to follow this widget's.
            _recolor.Add(() =>
            {
                var r = _timerSeg.Resources;
                r["AuraSidebarBrush"] = Ink(20);
                r["AuraBorderHairlineBrush"] = Ink(28);
                r["AuraElevatedBrush"] = _isDark ? Ink(46) : FrozenBrush(Color.FromArgb(225, 255, 255, 255));
                r["AuraBorderStrongBrush"] = Ink(34);
                r["AuraInkPrimaryBrush"] = Ink(255);
                r["AuraInkSecondaryBrush"] = FrozenBrush(_inkSecondary);
            });

            _timerDisplay = new TextBlock { Text = "25:00", FontSize = 38, FontWeight = FontWeights.Light, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
            Typography.SetNumeralAlignment(_timerDisplay, FontNumeralAlignment.Tabular);
            _timerLabel = new TextBlock { Text = "Pomodoro", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 10) };
            stack.Children.Add(_timerDisplay); stack.Children.Add(_timerLabel);

            var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            _timerToggleBtn = MakeMiniPillButton("Start", ToggleTimer);
            _timerToggleBtn.Padding = new Thickness(22, 6, 22, 6);
            _timerToggleBtn.Margin = new Thickness(0, 0, 8, 0);
            var resetBtn = MakeMiniPillButton("Reset", ResetTimer);
            resetBtn.Padding = new Thickness(16, 6, 16, 6);
            controls.Children.Add(_timerToggleBtn); controls.Children.Add(resetBtn);
            stack.Children.Add(controls);

            _cardBorder.Child = stack;
            UpdateTimerVisuals();
            return _cardBorder;
        }

        private FrameworkElement BuildMediaPlayer()
        {
            // Serpantinum MusicFace-inspired layout: rounded album art cover on left,
            // crisp source badge + live dot, bold title, artist, slim progress bar, and tactile square transport pills.
            _cardBorder = MakeGlassCard(338, 126, 22, new Thickness(14, 13, 14, 13));
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left: 96x96 rounded album art cover with fallback gradient + music note vector
            var artClip = new RectangleGeometry(new Rect(0, 0, 96, 96), 14, 14);
            _mediaArtTile = new Border
            {
                Width = 96,
                Height = 96,
                CornerRadius = new CornerRadius(14),
                Clip = artClip,
                VerticalAlignment = VerticalAlignment.Center
            };
            var artLayer = new Grid { Width = 96, Height = 96 };
            _mediaArtGlyph = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 13,4 L 13,15.5 C 12.2,15 11.2,14.8 10.2,14.8 C 8.1,14.8 6.5,16.1 6.5,17.8 C 6.5,19.5 8.1,20.8 10.2,20.8 C 12.3,20.8 14,19.5 14,17.8 L 14,8 L 20,6.8 L 20,13.5 C 19.2,13 18.2,12.8 17.2,12.8 C 15.1,12.8 13.5,14.1 13.5,15.8 C 13.5,17.5 15.1,18.8 17.2,18.8 C 19.3,18.8 21,17.5 21,15.8 L 21,2.2 Z"),
                Stretch = Stretch.Uniform,
                Width = 34,
                Height = 34,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.88
            };
            _mediaArtImage = new Image
            {
                Width = 96,
                Height = 96,
                Stretch = Stretch.UniformToFill,
                Visibility = Visibility.Collapsed
            };
            RenderOptions.SetBitmapScalingMode(_mediaArtImage, BitmapScalingMode.HighQuality);
            artLayer.Children.Add(_mediaArtGlyph);
            artLayer.Children.Add(_mediaArtImage);
            _mediaArtTile.Child = artLayer;
            layout.Children.Add(_mediaArtTile);

            // Right column: source + title + artist, slim progress bar, transport buttons
            var right = new Grid { Margin = new Thickness(14, 0, 0, 0) };
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var meta = new StackPanel();
            var sourceRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _mediaLiveDot = new Ellipse
            {
                Width = 5.5,
                Height = 5.5,
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            _mediaSource = new TextBlock { Text = "NOW PLAYING", FontSize = 9.5, FontWeight = FontWeights.Bold };
            sourceRow.Children.Add(_mediaLiveDot);
            sourceRow.Children.Add(_mediaSource);

            _mediaTitle = new TextBlock { Text = "Nothing playing", FontSize = 14.5, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
            _mediaArtist = new TextBlock { Text = string.Empty, FontSize = 11.5, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0), Visibility = Visibility.Collapsed };
            meta.Children.Add(sourceRow);
            meta.Children.Add(_mediaTitle);
            meta.Children.Add(_mediaArtist);
            right.Children.Add(meta);

            _mediaProgressRow = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4), Visibility = Visibility.Collapsed };
            _mediaProgressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _mediaProgressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _mediaProgressRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _mediaElapsedText = new TextBlock { Text = "0:00", FontSize = 9.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            Typography.SetNumeralAlignment(_mediaElapsedText, FontNumeralAlignment.Tabular);
            _mediaDurationText = new TextBlock { Text = "0:00", FontSize = 9.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            Typography.SetNumeralAlignment(_mediaDurationText, FontNumeralAlignment.Tabular);

            _mediaProgressFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            _mediaProgressTrack = new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Child = _mediaProgressFill };
            Grid.SetColumn(_mediaProgressTrack, 1);
            Grid.SetColumn(_mediaDurationText, 2);
            _mediaProgressRow.Children.Add(_mediaElapsedText);
            _mediaProgressRow.Children.Add(_mediaProgressTrack);
            _mediaProgressRow.Children.Add(_mediaDurationText);
            Grid.SetRow(_mediaProgressRow, 1);
            right.Children.Add(_mediaProgressRow);

            var transport = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
            _mediaPrevBtn = MakeMediaSquareButton("M 8,1.5 L 3,5.5 L 8,9.5 Z M 1.5,1.5 L 2.8,1.5 L 2.8,9.5 L 1.5,9.5 Z", () => TriggerMediaAction(0), isAccent: false, out _);
            _mediaPlayBtn = MakeMediaSquareButton("M 2.2,1.2 L 9.4,5.5 L 2.2,9.8 Z", () => TriggerMediaAction(1), isAccent: true, out _mediaPlayIcon);
            _mediaPlayBtn.Margin = new Thickness(7, 0, 7, 0);
            _mediaNextBtn = MakeMediaSquareButton("M 2,1.5 L 7,5.5 L 2,9.5 Z M 7.2,1.5 L 8.5,1.5 L 8.5,9.5 L 7.2,9.5 Z", () => TriggerMediaAction(2), isAccent: false, out _);
            transport.Children.Add(_mediaPrevBtn);
            transport.Children.Add(_mediaPlayBtn);
            transport.Children.Add(_mediaNextBtn);
            Grid.SetRow(transport, 2);
            right.Children.Add(transport);

            Grid.SetColumn(right, 1);
            layout.Children.Add(right);

            _cardBorder.Child = layout;
            return _cardBorder;
        }

        private Border MakeMediaSquareButton(string pathData, Action onClick, bool isAccent, out System.Windows.Shapes.Path glyphPath)
        {
            var scale = new ScaleTransform(1.0, 1.0);
            glyphPath = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(pathData),
                Fill = FrozenBrush(isAccent ? (_isDark ? Color.FromRgb(0x0E, 0x12, 0x1A) : Colors.White) : _inkPrimary),
                Stretch = Stretch.Uniform,
                Width = 10.5,
                Height = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var btn = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(9),
                Cursor = Cursors.Hand,
                Tag = "InteractiveWidgetControl",
                BorderThickness = new Thickness(isAccent ? 0 : 1),
                BorderBrush = FrozenBrush(Color.FromArgb(_isDark ? (byte)46 : (byte)36, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42)),
                Background = FrozenBrush(isAccent ? _accentColor : Color.FromArgb(_isDark ? (byte)38 : (byte)24, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42)),
                Child = glyphPath,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = scale
            };
            btn.MouseEnter += (_, _) =>
            {
                Color hoverBase = isAccent ? MixColor(_accentColor, Colors.White, 0.16) : Color.FromArgb(_isDark ? (byte)64 : (byte)40, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42);
                btn.Background = FrozenBrush(hoverBase);
            };
            btn.MouseLeave += (_, _) =>
            {
                Color restBase = isAccent ? _accentColor : Color.FromArgb(_isDark ? (byte)38 : (byte)24, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42);
                btn.Background = FrozenBrush(restBase);
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
            };
            // Handle PreviewMouseLeftButtonDown + MouseLeftButtonUp directly so clicks succeed reliably inside WS_EX_NOACTIVATE desktop widgets.
            btn.PreviewMouseLeftButtonDown += (_, e) =>
            {
                scale.ScaleX = 0.90;
                scale.ScaleY = 0.90;
                e.Handled = true;
            };
            btn.MouseLeftButtonUp += (_, e) =>
            {
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
                e.Handled = true;
                onClick();
            };
            return btn;
        }

        private sealed class BarRow
        {
            public FrameworkElement Root = null!;
            public TextBlock Name = null!, Value = null!;
            public Border Track = null!, Fill = null!;
            public double Share;
        }

        private const double BarWidth = 248;
        private readonly List<BarRow> _barRows = new();
        private readonly List<TextBlock> _plainTitles = new();
        private readonly List<TextBlock> _plainNotes = new();

        /// <summary>A heading and up to three labelled bars.</summary>
        private FrameworkElement BuildBars(string heading)
        {
            _cardBorder = MakeGlassCard(286, 162, 22, new Thickness(18, 14, 18, 14));
            var stack = new StackPanel();
            var title = new TextBlock { Text = heading, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
            _plainTitles.Add(title);
            stack.Children.Add(title);
            for (int i = 0; i < 3; i++)
            {
                var row = new BarRow
                {
                    Name = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150, HorizontalAlignment = HorizontalAlignment.Left },
                    Value = new TextBlock { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right },
                    Fill = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left },
                };
                Typography.SetNumeralAlignment(row.Value, FontNumeralAlignment.Tabular);
                row.Track = new Border { Width = BarWidth, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 4, 0, 0), Child = row.Fill };
                var texts = new Grid();
                texts.Children.Add(row.Name);
                texts.Children.Add(row.Value);
                row.Root = new StackPanel { Margin = new Thickness(0, 0, 0, 9), Visibility = Visibility.Collapsed, Children = { texts, row.Track } };
                _barRows.Add(row);
                stack.Children.Add(row.Root);
            }
            _cardBorder.Child = stack;
            return _cardBorder;
        }

        private void ShowBars(IReadOnlyList<(string Name, string Value, double Share)> bars)
        {
            for (int i = 0; i < _barRows.Count; i++)
            {
                var row = _barRows[i];
                row.Root.Visibility = i < bars.Count ? Visibility.Visible : Visibility.Collapsed;
                if (i >= bars.Count) continue;
                // The card keeps its size, so two bars spread out over it.
                ((FrameworkElement)row.Root).Margin = new Thickness(0, bars.Count == 2 ? 6 : 0, 0, bars.Count == 2 ? 16 : 9);
                row.Name.Text = bars[i].Name;
                row.Value.Text = bars[i].Value;
                row.Share = Math.Max(0.0, Math.Min(1.0, bars[i].Share));
                // Whole pixels: a day bar then changes, and redraws, only every few minutes.
                row.Fill.Width = Math.Max(5, Math.Round(BarWidth * row.Share));
            }
            PaintBars();
        }

        private void PaintBars()
        {
            foreach (var row in _barRows)
            {
                bool nearlyFull = _kind == WidgetKind.Storage && row.Share >= 0.9;
                Color c = nearlyFull ? StandOut(Color.FromRgb(0xE0, 0x6C, 0x75)) : _accentColor;
                if ((row.Fill.Background as SolidColorBrush)?.Color != c) row.Fill.Background = FrozenBrush(c);
            }
        }

        private void ReadDrives()
        {
            // Off the UI thread: a sleeping hard disk can take seconds to answer.
            System.Threading.Tasks.Task.Run(() =>
            {
                var bars = new List<(string, string, double)>();
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize <= 0) continue;
                        string letter = d.Name.TrimEnd('\\');
                        string name = string.IsNullOrWhiteSpace(d.VolumeLabel) ? $"Drive ({letter})" : $"{d.VolumeLabel} ({letter})";
                        bars.Add((name, FormatBytes(d.AvailableFreeSpace) + " free", 1.0 - (double)d.TotalFreeSpace / d.TotalSize));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                // shortcut: the card has room for three drives; make it grow if people ask for more.
                Root.Dispatcher.BeginInvoke(new Action(() => ShowBars(bars)));
            });
        }

        private System.Windows.Shapes.Path? _downArrow, _upArrow;
        private TextBlock? _downText, _upText;
        private bool _netReadInFlight;
        private NetworkSpeedReader? _netReader;

        private FrameworkElement BuildNetwork()
        {
            _cardBorder = MakeGlassCard(226, 110, 22, new Thickness(18, 14, 18, 14));
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            FrameworkElement Line(string arrow, string note, out System.Windows.Shapes.Path glyph, out TextBlock value)
            {
                glyph = new System.Windows.Shapes.Path { Data = Geometry.Parse(arrow), Width = 13, Height = 15, Stretch = Stretch.Uniform, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                value = new TextBlock { Text = FormatSpeed(0), FontSize = 20, FontWeight = FontWeights.Light, Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
                var label = new TextBlock { Text = note, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                _plainTitles.Add(value);
                _plainNotes.Add(label);
                return new Grid { Margin = new Thickness(0, 3, 0, 3), Children = { glyph, value, label } };
            }
            stack.Children.Add(Line("M 6,1 V 13 M 1,8 L 6,13 L 11,8", "Download", out _downArrow, out _downText));
            stack.Children.Add(Line("M 6,13 V 1 M 1,6 L 6,1 L 11,6", "Upload", out _upArrow, out _upText));
            _cardBorder.Child = stack;
            return _cardBorder;
        }

        private void ShowSpeeds(double down, double up)
        {
            if (_downText != null) _downText.Text = FormatSpeed(down);
            if (_upText != null) _upText.Text = FormatSpeed(up);
        }

        private void ReadNetwork()
        {
            if (_netReadInFlight) return;
            _netReadInFlight = true;
            var reader = _netReader ??= new NetworkSpeedReader();
            System.Threading.Tasks.Task.Run(reader.Read).ContinueWith(t => Root.Dispatcher.BeginInvoke(new Action(() =>
            {
                _netReadInFlight = false;
                if (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) ShowSpeeds(t.Result.Down, t.Result.Up);
            })));
        }

        private FrameworkElement BuildQuickNotes()
        {
            _cardBorder = MakeGlassCard(286, 190, 22, new Thickness(18, 14, 18, 14));
            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            var notesTitle = new TextBlock { Text = "Quick notes", FontSize = 13, FontWeight = FontWeights.SemiBold };
            var notesHint = new TextBlock { Text = "Local only", FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            header.Children.Add(notesTitle);
            header.Children.Add(notesHint);
            _recolor.Add(() =>
            {
                notesTitle.Foreground = FrozenBrush(_inkPrimary);
                notesHint.Foreground = FrozenBrush(Color.FromArgb(_onWallpaper || _otherInk ? (byte)230 : (byte)150, _inkSecondary.R, _inkSecondary.G, _inkSecondary.B));
            });
            layout.Children.Add(header);

            _notesBox = new TextBox
            {
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 12.5, Cursor = Cursors.IBeam,
            };
            string? savedNotes = _interactive ? LoadNotesText() : string.Empty;
            _notesBox.Text = savedNotes ?? "Your notes could not be opened. Turn this widget off and on to try again.";
            _notesBox.IsReadOnly = savedNotes == null;
            if (_interactive && savedNotes != null)
            {
                _notesSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                _notesSaveTimer.Tick += (_, _) => { _notesSaveTimer.Stop(); SaveNotes(); };
                _notesBox.TextChanged += (_, _) => { _notesDirty = true; _notesSaveTimer.Stop(); _notesSaveTimer.Start(); };
            }
            Grid.SetRow(_notesBox, 1); layout.Children.Add(_notesBox);
            _cardBorder.Child = layout;
            return _cardBorder;
        }

        private Button MakeMiniPillButton(string text, Action onClick)
        {
            var btn = new Button
            {
                Content = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Padding = new Thickness(10, 5, 10, 5),
                Cursor = Cursors.Hand, FocusVisualStyle = null, BorderThickness = new Thickness(1),
                BorderBrush = FrozenBrush(Color.FromArgb(40, 255, 255, 255)),
                Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255))
            };
            var tpl = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;
            btn.Template = tpl;
            _recolor.Add(() => btn.Foreground = FrozenBrush(_inkPrimary));
            btn.Click += (_, _) => onClick();
            return btn;
        }

        public void SetWeatherCity(string city, bool refreshNow)
        {
            string trimmed = (city ?? string.Empty).Trim();
            if (_kind == WidgetKind.SunMoon && trimmed != _weatherCity) { _sunPlaceNext = DateTime.MinValue; _sunPlace = null; }
            _weatherCity = trimmed;
            if (refreshNow && _kind == WidgetKind.SunMoon) TickUpdate();
            if (refreshNow && _kind == WidgetKind.Weather)
            {
                RefreshWeather(force: true);
            }
        }

        public void RefreshWeather(bool force)
        {
            if (_demoWeather || _weatherFetchInFlight || _kind != WidgetKind.Weather) return;
            _weatherFetchInFlight = true;
            string q = _weatherCity;
            WeatherWidgetService.GetWeatherAsync(q, force).ContinueWith(t =>
            {
                WeatherSnapshot? snap = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? t.Result : null;
                Root.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _weatherFetchInFlight = false;
                    if (snap != null) ApplyWeatherSnapshot(snap);
                    else if (_weatherCond != null) _weatherCond.Text = "Offline";
                }));
            });
        }

        private void ApplyWeatherSnapshot(WeatherSnapshot snap)
        {
            var (label, iconKind) = WeatherWidgetService.DescribeWmoCode(snap.WeatherCode, snap.IsDay);
            if (_weatherTemp != null) _weatherTemp.Text = $"{Math.Round(snap.TemperatureC):F0}°";
            if (_weatherCond != null) _weatherCond.Text = label;
            if (_weatherCityLine != null) _weatherCityLine.Text = $"{snap.City} · {Math.Round(snap.WindKmh):F0} km/h";
            if (_weatherIconHost != null) _weatherIconHost.Child = BuildWeatherIcon(_weatherIconKind = iconKind);
        }

        private DropShadowEffect MakeLegibilityShadow() => _isDark ? SharedLegibilityShadow : SharedLegibilityGlow;

        public void ApplyTheme(string? fontFamily, double opacity, bool reducedTransparency)
        {
            if (!string.IsNullOrWhiteSpace(fontFamily)) _fontFamily = fontFamily!;
            _opacity = Math.Max(0.0, Math.Min(1.0, opacity));
            _reducedTrans = reducedTransparency;
            ResolvePalette();
            foreach (var recolor in _recolor) recolor();
            var ff = new FontFamily(_fontFamily);
            bool zeroBg = !_reducedTrans && _glass <= 0.01;
            bool lowBg = !_reducedTrans && _glass <= 0.18;
            DropShadowEffect? textShadow = lowBg ? MakeLegibilityShadow() : null;

            if (_cardBorder != null)
            {
                _cardBorder.Background = GlassFill();
                if (zeroBg && _kind == WidgetKind.Battery)
                {
                    _cardBorder.BorderThickness = new Thickness(1.5);
                    _cardBorder.BorderBrush = FrozenBrush(Color.FromArgb(115, _inkPrimary.R, _inkPrimary.G, _inkPrimary.B));
                }
                else
                {
                    _cardBorder.BorderThickness = new Thickness(1);
                    _cardBorder.BorderBrush = zeroBg ? Brushes.Transparent : MakeGlassRimBrush(_isDark);
                }
                _cardBorder.Opacity = 1.0;
                _cardBorder.Effect = (_interactive && !zeroBg) ? MakeCardShadow(_isDark, _glass) : null;
            }
            if (_cardBevel != null)
            {
                _cardBevel.Visibility = zeroBg ? Visibility.Collapsed : Visibility.Visible;
                _cardBevel.BorderBrush = MakeInnerBevelBrush(_isDark, _glass);
            }

            if (_analogDial != null)
            {
                if (zeroBg)
                {
                    _analogDial.Fill = Brushes.Transparent;
                    _analogDial.Stroke = Brushes.Transparent;
                    _analogDial.Effect = null;
                }
                else
                {
                    byte dialA = (byte)Math.Round(_glass * 224);
                    _analogDial.Fill = FrozenBrush(Color.FromArgb(dialA, _surfaceColor.R, _surfaceColor.G, _surfaceColor.B));
                    _analogDial.Stroke = MakeGlassRimBrush(_isDark);
                    if (_interactive) _analogDial.Effect = MakeCardShadow(_isDark, _glass);
                }
                if (_hourHand != null) { _hourHand.Fill = FrozenBrush(_inkPrimary); _hourHand.Effect = textShadow; }
                if (_minHand != null) { _minHand.Fill = FrozenBrush(_accentColor); _minHand.Effect = textShadow; }
                if (_secPill != null) _secPill.Background = FrozenBrush(MixColor(_accentColor, Colors.White, _otherInk ? 0.0 : 0.35));
            }

            var inkPrimBrush = FrozenBrush(_inkPrimary);
            var inkSecBrush = FrozenBrush(_inkSecondary);
            var accentBrush = FrozenBrush(_accentColor);

            if (_digHour != null) { _digHour.FontFamily = ff; _digHour.Foreground = inkPrimBrush; }
            if (_digMin != null) { _digMin.FontFamily = ff; _digMin.Foreground = FrozenBrush(MixColor(_accentColor, Colors.White, _isDark ? 0.16 : 0.0)); }
            if (_digHour != null && _digMin != null) _digHour.Effect = _digMin.Effect = _otherInk && !_isDark ? textShadow : _digitShadow;
            if (_digDate != null) { _digDate.FontFamily = ff; _digDate.Foreground = FrozenBrush(MixColor(_accentColor, _isDark ? Colors.White : _inkPrimary, _isDark ? 0.28 : 0.08)); _digDate.Effect = textShadow; }
            if (_digDatePill != null) { _digDatePill.Background = zeroBg ? Brushes.Transparent : FrozenBrush(Color.FromArgb((byte)Math.Round((_isDark ? 52 : 36) * _glass), _accentColor.R, _accentColor.G, _accentColor.B)); }

            var trackBrush = FrozenBrush(Color.FromArgb(lowBg ? (byte)76 : (byte)46, _inkPrimary.R, _inkPrimary.G, _inkPrimary.B));
            if (_cpuText != null) { _cpuText.FontFamily = ff; _cpuText.Foreground = inkPrimBrush; _cpuText.Effect = textShadow; }
            if (_gpuText != null) { _gpuText.FontFamily = ff; _gpuText.Foreground = inkPrimBrush; _gpuText.Effect = textShadow; }
            if (_ramText != null) { _ramText.FontFamily = ff; _ramText.Foreground = inkPrimBrush; _ramText.Effect = textShadow; }
            if (_ramSubText != null) { _ramSubText.FontFamily = ff; _ramSubText.Foreground = inkPrimBrush; _ramSubText.Effect = textShadow; }
            if (_cpuTrack != null) _cpuTrack.Stroke = trackBrush;
            if (_gpuTrack != null) _gpuTrack.Stroke = trackBrush;
            if (_ramTrack != null) _ramTrack.Stroke = trackBrush;
            if (_cpuRing != null) { _cpuRing.Stroke = accentBrush; _cpuRing.Effect = textShadow; }
            if (_gpuRing != null) { _gpuRing.Stroke = FrozenBrush(StandOut(Color.FromRgb(0x5E, 0xB8, 0x8A))); _gpuRing.Effect = textShadow; }
            if (_ramRing != null) { _ramRing.Stroke = FrozenBrush(StandOut(MixColor(_accentColor, Color.FromRgb(0xA4, 0x8F, 0xE2), 0.45))); _ramRing.Effect = textShadow; }
            if (_sparkLine != null) { _sparkLine.Stroke = accentBrush; _sparkLine.Effect = textShadow; }
            if (_sparkFill != null)
            {
                var sg = new LinearGradientBrush(Color.FromArgb(88, _accentColor.R, _accentColor.G, _accentColor.B), Color.FromArgb(0, _accentColor.R, _accentColor.G, _accentColor.B), 90);
                sg.Freeze();
                _sparkFill.Fill = sg;
            }

            if (_calMonth != null) { _calMonth.FontFamily = ff; _calMonth.Foreground = inkPrimBrush; _calMonth.Effect = textShadow; }
            if (_calYear != null) { _calYear.FontFamily = ff; _calYear.Foreground = accentBrush; _calYear.Effect = textShadow; }
            if (_calYearBadge != null) _calYearBadge.Background = zeroBg ? Brushes.Transparent : FrozenBrush(Color.FromArgb(44, _accentColor.R, _accentColor.G, _accentColor.B));
            _calRenderedDay = -1;

            if (_batPct != null) { _batPct.FontFamily = ff; _batPct.Foreground = inkPrimBrush; _batPct.Effect = textShadow; }
            if (_batSub != null) { _batSub.FontFamily = ff; _batSub.Foreground = inkSecBrush; _batSub.Effect = textShadow; }
            if (_timerDisplay != null) { _timerDisplay.FontFamily = ff; _timerDisplay.Foreground = inkPrimBrush; _timerDisplay.Effect = textShadow; }
            if (_timerLabel != null) { _timerLabel.FontFamily = ff; _timerLabel.Foreground = inkSecBrush; _timerLabel.Effect = textShadow; }
            if (_mediaTitle != null) { _mediaTitle.FontFamily = ff; _mediaTitle.Foreground = inkPrimBrush; _mediaTitle.Effect = textShadow; }
            if (_mediaArtist != null) { _mediaArtist.FontFamily = ff; _mediaArtist.Foreground = inkSecBrush; _mediaArtist.Effect = textShadow; }
            if (_mediaSource != null) { _mediaSource.FontFamily = ff; _mediaSource.Foreground = accentBrush; _mediaSource.Effect = textShadow; }
            if (_mediaLiveDot != null) _mediaLiveDot.Fill = accentBrush;
            if (_mediaElapsedText != null) { _mediaElapsedText.FontFamily = ff; _mediaElapsedText.Foreground = inkSecBrush; _mediaElapsedText.Effect = textShadow; }
            if (_mediaDurationText != null) { _mediaDurationText.FontFamily = ff; _mediaDurationText.Foreground = inkSecBrush; _mediaDurationText.Effect = textShadow; }
            if (_mediaProgressTrack != null) _mediaProgressTrack.Background = FrozenBrush(Color.FromArgb(_isDark ? (byte)54 : (byte)36, _inkPrimary.R, _inkPrimary.G, _inkPrimary.B));
            if (_mediaProgressFill != null) _mediaProgressFill.Background = accentBrush;
            if (_mediaArtTile != null)
            {
                var artGrad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                artGrad.GradientStops.Add(new GradientStop(Color.FromArgb(220, _accentColor.R, _accentColor.G, _accentColor.B), 0.0));
                artGrad.GradientStops.Add(new GradientStop(Color.FromArgb(235, (byte)(_accentColor.R / 3 + 18), (byte)(_accentColor.G / 3 + 22), (byte)(_accentColor.B / 3 + 38)), 1.0));
                artGrad.Freeze();
                _mediaArtTile.Background = artGrad;
            }
            if (_mediaArtGlyph != null) _mediaArtGlyph.Fill = FrozenBrush(Color.FromArgb(228, 255, 255, 255));
            if (_mediaPlayBtn != null) _mediaPlayBtn.Background = accentBrush;
            if (_mediaPlayIcon != null) _mediaPlayIcon.Fill = FrozenBrush(_isDark ? Color.FromRgb(0x0E, 0x12, 0x1A) : Colors.White);
            var sqBg = FrozenBrush(Color.FromArgb(_isDark ? (byte)38 : (byte)24, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42));
            var sqBorder = FrozenBrush(Color.FromArgb(_isDark ? (byte)46 : (byte)36, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42));
            if (_mediaPrevBtn != null) { _mediaPrevBtn.Background = sqBg; _mediaPrevBtn.BorderBrush = sqBorder; if (_mediaPrevBtn.Child is System.Windows.Shapes.Path gp) gp.Fill = inkPrimBrush; }
            if (_mediaNextBtn != null) { _mediaNextBtn.Background = sqBg; _mediaNextBtn.BorderBrush = sqBorder; if (_mediaNextBtn.Child is System.Windows.Shapes.Path gn) gn.Fill = inkPrimBrush; }
            if (_weatherTemp != null) { _weatherTemp.FontFamily = ff; _weatherTemp.Foreground = inkPrimBrush; _weatherTemp.Effect = textShadow; }
            if (_weatherCond != null) { _weatherCond.FontFamily = ff; _weatherCond.Foreground = inkPrimBrush; _weatherCond.Effect = textShadow; }
            if (_weatherCityLine != null) { _weatherCityLine.FontFamily = ff; _weatherCityLine.Foreground = inkSecBrush; _weatherCityLine.Effect = textShadow; }
            if (_weatherIconHost != null) { _weatherIconHost.Effect = textShadow; _weatherIconHost.Child = BuildWeatherIcon(_weatherIconKind); }
            if (_notesBox != null) { _notesBox.FontFamily = ff; _notesBox.Foreground = inkPrimBrush; _notesBox.CaretBrush = accentBrush; _notesBox.Effect = textShadow; }

            foreach (var row in _barRows)
            {
                row.Name.FontFamily = row.Value.FontFamily = ff;
                row.Name.Foreground = inkPrimBrush;
                row.Value.Foreground = inkSecBrush;
                row.Track.Background = trackBrush;
                row.Name.Effect = row.Value.Effect = textShadow;
            }
            if (_barRows.Count > 0) PaintBars();
            foreach (var tb in _plainTitles) { tb.FontFamily = ff; tb.Foreground = inkPrimBrush; tb.Effect = textShadow; }
            foreach (var tb in _plainNotes) { tb.FontFamily = ff; tb.Foreground = inkSecBrush; tb.Effect = textShadow; }
            if (_downArrow != null) _downArrow.Stroke = accentBrush;
            if (_upArrow != null) _upArrow.Stroke = FrozenBrush(StandOut(Color.FromRgb(0x5E, 0xB8, 0x8A)));

            TickUpdate();
        }

        public void TickUpdate()
        {
            if (_sleeping) return;
            var now = _interactive ? DateTime.Now : new DateTime(2026, 9, 15, 10, 9, 36);
            switch (_kind)
            {
                case WidgetKind.AnalogClock:
                    if (_hourRot != null) _hourRot.Angle = (now.Hour % 12) * 30.0 + now.Minute * 0.5 + now.Second * (0.5 / 60.0);
                    if (_minRot != null) _minRot.Angle = now.Minute * 6.0 + now.Second * 0.1;
                    if (_secRot != null) _secRot.Angle = now.Second * 6.0;
                    break;
                case WidgetKind.DigitalClock:
                    if (now.Minute != _lastDigMinute || now.Day != _lastDigDay)
                    {
                        _lastDigMinute = now.Minute;
                        _lastDigDay = now.Day;
                        if (_digHour != null) _digHour.Text = now.ToString("HH");
                        if (_digMin != null) _digMin.Text = now.ToString("mm");
                        if (_digDate != null) _digDate.Text = now.ToString("ddd, MMM d");
                    }
                    break;
                case WidgetKind.SystemStats:
                    if (_interactive || _cpuHistory.Count == 0)
                    {
                        double cpu = SampleCpuPercent();
                        var mem = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                        uint memPct = GlobalMemoryStatusEx(ref mem) ? mem.dwMemoryLoad : 0;
                        double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
                        _cpuHistory.Add(cpu);
                        if (_cpuHistory.Count > 24) _cpuHistory.RemoveAt(0);
                        UpdateStatsVisuals(cpu, _lastGpuPct, memPct, usedGb);
                        // Reading every GPU engine is the costly part of this widget, so it runs at half the pace.
                        if (_interactive && !_gpuSampleInFlight && _gpuTurn++ % 2 == 0)
                        {
                            _gpuSampleInFlight = true;
                            System.Threading.Tasks.Task.Run(() => _gpuReader.Value.SamplePercent()).ContinueWith(t =>
                            {
                                _gpuSampleInFlight = false;
                                if (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)
                                {
                                    _lastGpuPct = t.Result;
                                }
                            });
                        }
                    }
                    break;
                case WidgetKind.Weather:
                    if (_demoWeather)
                    {
                        ApplyWeatherSnapshot(new WeatherSnapshot { City = "Oslo", TemperatureC = 19, WindKmh = 11, WeatherCode = 2, IsDay = true });
                    }
                    else
                    {
                        RefreshWeather(force: false);
                    }
                    break;
                case WidgetKind.Calendar:
                    if (_calRenderedDay != now.Day) { _calRenderedDay = now.Day; RebuildCalendarGrid(now); }
                    break;
                case WidgetKind.Battery:
                    UpdateBatteryVisuals();
                    break;
                case WidgetKind.Storage:
                    if (_interactive) ReadDrives();
                    break;
                case WidgetKind.Network:
                    if (_interactive) ReadNetwork();
                    break;
                case WidgetKind.Progress:
                    ShowBars(DescribeProgress(now));
                    break;
                case WidgetKind.Tasks: ShowTasks(); break;
                case WidgetKind.WorldClock: ShowCities(now); break;
                case WidgetKind.Countdown: ShowCountdown(now); break;
                case WidgetKind.Habits: ShowHabits(now); break;
                case WidgetKind.SunMoon: ShowSunMoon(now); break;
                case WidgetKind.Breathe: StepBreathing(); break;
                case WidgetKind.FocusTimer:
                    SyncTimer();
                    UpdateTimerVisuals();
                    break;
                case WidgetKind.MediaPlayer:
                    UpdateMediaInfo();
                    break;
            }
        }

        private void TriggerMediaAction(int kind)
        {
            if (_demoMedia) return;
            if (kind == 1)
            {
                // Optimistic toggle for crisp instant feedback.
                UpdatePlayPauseIcon(!_mediaIsPlaying);
            }
            System.Threading.Tasks.Task.Run(() =>
            {
                bool handled = kind switch
                {
                    0 => WindowsMediaSessionReader.TrySkipPrevious(),
                    1 => WindowsMediaSessionReader.TryTogglePlayPause(),
                    2 => WindowsMediaSessionReader.TrySkipNext(),
                    _ => false
                };
                if (!handled)
                {
                    byte vk = kind switch { 0 => VkMediaPrevTrack, 2 => VkMediaNextTrack, _ => VkMediaPlayPause };
                    SendMediaKey(vk);
                }
            }).ContinueWith(_ =>
            {
                System.Threading.Tasks.Task.Delay(220).ContinueWith(__ =>
                {
                    Root.Dispatcher.BeginInvoke(new Action(UpdateMediaInfo));
                });
                System.Threading.Tasks.Task.Delay(700).ContinueWith(__ =>
                {
                    Root.Dispatcher.BeginInvoke(new Action(UpdateMediaInfo));
                });
            });
        }

        private void UpdateMediaInfo()
        {
            if (_mediaTitle == null || _mediaSource == null) return;
            if (_demoMedia)
            {
                _mediaSource.Text = "SPOTIFY";
                _mediaTitle.Text = "Midnight Reflections";
                if (_mediaArtist != null)
                {
                    _mediaArtist.Text = "Ambient Sessions";
                    _mediaArtist.Visibility = Visibility.Visible;
                }
                if (_mediaLiveDot != null) _mediaLiveDot.Visibility = Visibility.Visible;
                UpdateMediaProgress(TimeSpan.FromSeconds(104), TimeSpan.FromSeconds(248));
                UpdatePlayPauseIcon(isPlaying: true);
                ApplyDemoAlbumArtwork();
                return;
            }

            if (Interlocked.CompareExchange(ref _mediaQueryInFlight, 1, 0) != 0)
            {
                // Smoothly advance elapsed time between async SMTC polls when playing.
                if (_mediaIsPlaying && _mediaLastDur > TimeSpan.Zero)
                {
                    TimeSpan est = _mediaLastPos + (DateTime.UtcNow - _mediaLastPollUtc);
                    if (est > _mediaLastDur) est = _mediaLastDur;
                    UpdateMediaProgress(est, _mediaLastDur);
                }
                return;
            }

            WindowsMediaSessionReader.GetCurrentSessionAsync().ContinueWith(t =>
            {
                MediaSessionSnapshot snap = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion
                    ? t.Result
                    : new MediaSessionSnapshot();

                Root.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (snap.HasSession && !string.IsNullOrWhiteSpace(snap.Title))
                        {
                            _mediaSource.Text = string.IsNullOrWhiteSpace(snap.SourceApp) ? "NOW PLAYING" : snap.SourceApp;
                            _mediaTitle.Text = snap.Title;
                            if (_mediaArtist != null)
                            {
                                _mediaArtist.Text = snap.Artist ?? string.Empty;
                                _mediaArtist.Visibility = string.IsNullOrWhiteSpace(snap.Artist) ? Visibility.Collapsed : Visibility.Visible;
                            }
                            if (_mediaLiveDot != null) _mediaLiveDot.Visibility = snap.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
                            UpdatePlayPauseIcon(snap.IsPlaying);
                            _mediaLastPollUtc = DateTime.UtcNow;
                            _mediaLastPos = snap.Position;
                            _mediaLastDur = snap.Duration;
                            UpdateMediaProgress(snap.Position, snap.Duration);

                            bool newTrack = !string.Equals(_lastMediaTrackKey, snap.TrackKey, StringComparison.Ordinal);
                            _lastMediaTrackKey = snap.TrackKey;
                            // The picture can change after the title, so compare it rather than only the track.
                            if (snap.ThumbnailBytes is { } art ? newTrack || _artBytes == null || !art.SequenceEqual(_artBytes) : newTrack)
                            {
                                _artBytes = snap.ThumbnailBytes;
                                ApplyAlbumArtBytes(snap.ThumbnailBytes);
                            }
                            if (_interactive)
                            {
                                MediaIntervalChanged?.Invoke(snap.IsPlaying ? TimeSpan.FromSeconds(3) : TimeSpan.FromSeconds(6));
                            }
                        }
                        else
                        {
                            _lastMediaTrackKey = null;
                            _artBytes = null;
                            _mediaLastDur = TimeSpan.Zero;
                            _mediaIdleTickCount++;
                            // Only scan window titles every 3rd idle tick to minimize idle CPU.
                            if (_mediaIdleTickCount == 1 || _mediaIdleTickCount % 3 == 0)
                            {
                                ApplyWindowTitleMediaFallback();
                            }
                            if (_interactive)
                            {
                                MediaIntervalChanged?.Invoke(TimeSpan.FromSeconds(6));
                            }
                        }
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _mediaQueryInFlight, 0);
                    }
                }));
            });
        }

        private void UpdateMediaProgress(TimeSpan position, TimeSpan duration)
        {
            if (_mediaProgressRow == null || _mediaProgressTrack == null || _mediaProgressFill == null || _mediaElapsedText == null || _mediaDurationText == null) return;
            if (duration <= TimeSpan.Zero)
            {
                _mediaProgressRow.Visibility = Visibility.Collapsed;
                return;
            }
            _mediaProgressRow.Visibility = Visibility.Visible;
            _mediaElapsedText.Text = WindowsMediaSessionReader.FormatMediaTime(position);
            _mediaDurationText.Text = WindowsMediaSessionReader.FormatMediaTime(duration);
            double ratio = Math.Max(0.0, Math.Min(1.0, position.TotalSeconds / Math.Max(1.0, duration.TotalSeconds)));
            double trackW = _mediaProgressTrack.ActualWidth > 10 ? _mediaProgressTrack.ActualWidth : 124.0;
            _mediaProgressFill.Width = Math.Round(trackW * ratio);
        }

        private void ApplyAlbumArtBytes(byte[]? bytes)
        {
            if (_mediaArtImage == null || _mediaArtGlyph == null) return;
            if (bytes == null || bytes.Length == 0)
            {
                _mediaArtImage.Source = null;
                _mediaArtImage.Visibility = Visibility.Collapsed;
                _mediaArtGlyph.Visibility = Visibility.Visible;
                return;
            }
            try
            {
                using var ms = new MemoryStream(bytes);
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.StreamSource = ms;
                bi.DecodePixelWidth = 192;
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.EndInit();
                bi.Freeze();
                _mediaArtImage.Source = bi;
                _mediaArtImage.Visibility = Visibility.Visible;
                _mediaArtGlyph.Visibility = Visibility.Collapsed;
            }
            catch
            {
                _mediaArtImage.Source = null;
                _mediaArtImage.Visibility = Visibility.Collapsed;
                _mediaArtGlyph.Visibility = Visibility.Visible;
            }
        }

        private void ApplyDemoAlbumArtwork()
        {
            if (_mediaArtTile == null || _mediaArtImage == null || _mediaArtGlyph == null) return;
            _mediaArtImage.Source = null;
            _mediaArtImage.Visibility = Visibility.Collapsed;
            _mediaArtGlyph.Visibility = Visibility.Visible;
            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x4F, 0x6D, 0xA8), 0.0));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x2B, 0x35, 0x5C), 0.55));
            grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x16, 0x1A, 0x2B), 1.0));
            grad.Freeze();
            _mediaArtTile.Background = grad;
        }

        private void ApplyWindowTitleMediaFallback()
        {
            if (_mediaTitle == null || _mediaSource == null) return;
            string foundTitle = string.Empty;
            string foundSource = "MEDIA KEYS";
            var sb = new StringBuilder(160);
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd)) return true;
                sb.Clear();
                if (GetWindowTextW(hwnd, sb, sb.Capacity) <= 0) return true;
                string t = sb.ToString();
                if (t.IndexOf(" - Spotify", StringComparison.OrdinalIgnoreCase) >= 0 || (t.IndexOf("Spotify", StringComparison.OrdinalIgnoreCase) >= 0 && t.Contains(" - ")))
                {
                    foundSource = "SPOTIFY"; foundTitle = t.Replace(" - Spotify", ""); return false;
                }
                if (t.IndexOf("YouTube", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    foundSource = "YOUTUBE"; foundTitle = t.Split(new[] { " - YouTube" }, StringSplitOptions.None)[0]; return false;
                }
                if (t.IndexOf("VLC media player", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    foundSource = "VLC"; foundTitle = t.Replace(" - VLC media player", ""); return false;
                }
                return true;
            }, IntPtr.Zero);

            _mediaSource.Text = foundSource;
            _mediaTitle.Text = string.IsNullOrWhiteSpace(foundTitle) ? "Nothing playing" : foundTitle;
            if (_mediaArtist != null) _mediaArtist.Visibility = Visibility.Collapsed;
            if (_mediaLiveDot != null) _mediaLiveDot.Visibility = Visibility.Collapsed;
            if (_mediaProgressRow != null) _mediaProgressRow.Visibility = Visibility.Collapsed;
            if (_mediaArtImage != null) { _mediaArtImage.Source = null; _mediaArtImage.Visibility = Visibility.Collapsed; }
            if (_mediaArtGlyph != null) _mediaArtGlyph.Visibility = Visibility.Visible;
            UpdatePlayPauseIcon(isPlaying: false);
        }

        private void UpdatePlayPauseIcon(bool isPlaying)
        {
            if (_mediaPlayIcon == null || _mediaIsPlaying == isPlaying) return;
            _mediaIsPlaying = isPlaying;
            _mediaPlayIcon.Data = Geometry.Parse(isPlaying ? "M 2,1.2 H 4.5 V 9.8 H 2 Z M 6.5,1.2 H 9 V 9.8 H 6.5 Z" : "M 2.2,1.2 L 9.4,5.5 L 2.2,9.8 Z");
        }

        private static void SendMediaKey(byte vk)
        {
            try
            {
                var inputs = new[]
                {
                    new MediaInput { type = InputKeyboard, U = new MediaInputUnion { ki = new MediaKeybdInput { wVk = vk, dwFlags = KeyEventFExtendedKey } } },
                    new MediaInput { type = InputKeyboard, U = new MediaInputUnion { ki = new MediaKeybdInput { wVk = vk, dwFlags = KeyEventFExtendedKey | KeyEventFKeyUp } } }
                };
                SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<MediaInput>());
            }
            catch { }
        }

        private void UpdateStatsVisuals(double cpu, double gpu, uint ramPct, double usedGb)
        {
            int cpuInt = (int)Math.Round(cpu);
            int gpuInt = (int)Math.Round(gpu);
            if (cpuInt != _lastCpuRounded)
            {
                _lastCpuRounded = cpuInt;
                if (_cpuText != null) _cpuText.Text = $"{cpuInt}%";
                if (_cpuRing != null) _cpuRing.Data = BuildArcGeometry(26, 26, 21, 0, Math.Max(4, cpu * 3.59));
            }
            if (gpuInt != _lastGpuRounded)
            {
                _lastGpuRounded = gpuInt;
                if (_gpuText != null) _gpuText.Text = $"{gpuInt}%";
                if (_gpuRing != null) _gpuRing.Data = BuildArcGeometry(26, 26, 21, 0, Math.Max(4, gpu * 3.59));
            }
            if (ramPct != _lastRamPct)
            {
                _lastRamPct = ramPct;
                if (_ramText != null) _ramText.Text = $"{ramPct}%";
                if (_ramRing != null) _ramRing.Data = BuildArcGeometry(26, 26, 21, 0, Math.Max(4, ramPct * 3.59));
            }
            if (_ramSubText != null) _ramSubText.Text = $"{usedGb:F1}G";

            if (_sparkLine != null && _sparkFill != null && _cpuHistory.Count >= 2)
            {
                const double w = 286, h = 48;
                var lineGeo = new StreamGeometry();
                var fillGeo = new StreamGeometry();
                using (var lc = lineGeo.Open())
                using (var fc = fillGeo.Open())
                {
                    double step = w / Math.Max(1, _cpuHistory.Count - 1);
                    for (int i = 0; i < _cpuHistory.Count; i++)
                    {
                        double x = i * step;
                        double y = h - (Math.Max(0, Math.Min(100, _cpuHistory[i])) / 100.0) * (h - 6) - 2;
                        if (i == 0) { lc.BeginFigure(new Point(x, y), false, false); fc.BeginFigure(new Point(0, h), true, true); fc.LineTo(new Point(x, y), false, false); }
                        else { lc.LineTo(new Point(x, y), true, true); fc.LineTo(new Point(x, y), false, false); }
                    }
                    fc.LineTo(new Point(w, h), false, false);
                }
                lineGeo.Freeze(); fillGeo.Freeze();
                _sparkLine.Data = lineGeo; _sparkFill.Data = fillGeo;
            }
        }

        private void RebuildCalendarGrid(DateTime today)
        {
            if (_calMonth != null) _calMonth.Text = today.ToString("MMMM");
            if (_calYear != null) _calYear.Text = today.Year.ToString();
            if (_calGrid == null) return;
            _calGrid.Children.Clear(); _calGrid.RowDefinitions.Clear(); _calGrid.ColumnDefinitions.Clear();
            for (int c = 0; c < 7; c++) _calGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var first = new DateTime(today.Year, today.Month, 1);
            int offset = ((int)first.DayOfWeek + 6) % 7;
            int rows = (int)Math.Ceiling((offset + DateTime.DaysInMonth(today.Year, today.Month)) / 7.0);
            for (int r = 0; r < rows; r++) _calGrid.RowDefinitions.Add(new RowDefinition());
            var start = first.AddDays(-offset);
            var ff = new FontFamily(_fontFamily);
            var accentBrush = FrozenBrush(_accentColor);
            var todayInk = FrozenBrush(_isDark ? Color.FromRgb(0x0F, 0x13, 0x1A) : Colors.White);
            var inMonthInk = FrozenBrush(_inkPrimary);
            var outMonthInk = FrozenBrush(Color.FromArgb(76, _inkSecondary.R, _inkSecondary.G, _inkSecondary.B));
            for (int i = 0; i < rows * 7; i++)
            {
                var d = start.AddDays(i);
                bool inMonth = d.Month == today.Month;
                bool isToday = inMonth && d.Day == today.Day;
                var cell = new Grid();
                if (isToday)
                {
                    cell.Children.Add(new System.Windows.Shapes.Path { Data = BuildScallopGeometry(15, 15, 13.5, 1.3, 8, 96), Width = 30, Height = 30, Fill = accentBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                }
                var tb = new TextBlock { Text = d.Day.ToString(), FontFamily = ff, FontSize = 11.5, FontWeight = isToday ? FontWeights.Bold : FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = isToday ? todayInk : (inMonth ? inMonthInk : outMonthInk) };
                cell.Children.Add(tb);
                Grid.SetRow(cell, i / 7); Grid.SetColumn(cell, i % 7);
                _calGrid.Children.Add(cell);
            }
        }

        private void UpdateBatteryVisuals()
        {
            if (_batWave == null || _batPct == null || _batSub == null) return;
            int pct; bool hasBattery, charging; string subtitle;
            if (_demoBatteryPct >= 0) { hasBattery = true; charging = true; pct = _demoBatteryPct; subtitle = "Charging"; }
            else if (GetSystemPowerStatus(out SystemPowerStatus sps) && sps.BatteryFlag != 128 && sps.BatteryLifePercent <= 100)
            {
                hasBattery = true; pct = sps.BatteryLifePercent;
                (charging, subtitle) = DescribeBattery(sps.ACLineStatus, sps.BatteryFlag, sps.BatteryLifeTime);
            }
            else { hasBattery = false; charging = true; pct = 100; subtitle = "Desktop AC"; }

            // Only a charging battery moves; otherwise draw again only when something on it changed.
            bool moving = hasBattery && charging && !AuraMotion.ShouldReduceMotion;
            string state = $"{pct}|{hasBattery}|{charging}|{subtitle}|{_accentColor}";
            if (_interactive) BatteryIntervalChanged?.Invoke(moving ? TimeSpan.FromMilliseconds(500) : TimeSpan.FromSeconds(10));
            if (!moving && state == _batteryState) return;
            _batteryState = state;
            _wavePhase += 0.22;
            const double w = 226, h = 72;
            double fillW = w * (hasBattery ? Math.Max(0.10, pct / 100.0) : 0.92);
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(0, 0), true, true);
                for (int i = 0; i <= 24; i++)
                {
                    double y = (i / 24.0) * h;
                    ctx.LineTo(new Point(Math.Min(w, Math.Max(0, fillW + Math.Sin(y * 0.14 + _wavePhase) * 4.5)), y), false, false);
                }
                ctx.LineTo(new Point(0, h), false, false);
            }
            geo.Freeze();
            Color waveColor = !hasBattery ? _accentColor : pct <= 15 ? Color.FromRgb(0xE0, 0x6C, 0x75) : pct <= 28 ? Color.FromRgb(0xE5, 0xB5, 0x67) : charging ? Color.FromRgb(0x5E, 0xB8, 0x8A) : _accentColor;
            if (_lastWaveFillBrush == null || _lastWaveColor != waveColor || _lastWaveHasBattery != hasBattery)
            {
                _lastWaveColor = waveColor;
                _lastWaveHasBattery = hasBattery;
                _lastWaveFillBrush = FrozenBrush(Color.FromArgb(hasBattery ? (byte)102 : (byte)64, waveColor.R, waveColor.G, waveColor.B));
                _batWave.Fill = _lastWaveFillBrush;
            }
            _batWave.Data = geo;
            _batPct.Text = hasBattery ? $"{pct}%" : "AC";
            _batSub.Text = subtitle;
        }

        private void ToggleTimer()
        {
            if (_timerRunning)
            {
                SyncTimer();
                _timerRunning = false;
            }
            else
            {
                _timerMarkUtc = DateTime.UtcNow.AddSeconds(_timerMode == "Stopwatch" ? -_stopwatchSeconds : _timerSeconds);
                _timerRunning = true;
            }
            UpdateTimerVisuals();
        }

        private void SyncTimer()
        {
            if (!_timerRunning) return;
            if (_timerMode == "Stopwatch")
            {
                _stopwatchSeconds = Math.Max(0, (int)(DateTime.UtcNow - _timerMarkUtc).TotalSeconds);
                return;
            }
            _timerSeconds = Math.Max(0, (int)Math.Ceiling((_timerMarkUtc - DateTime.UtcNow).TotalSeconds));
            if (_timerSeconds == 0) _timerRunning = false;
        }

        private void ResetTimer() { _timerRunning = false; _stopwatchSeconds = 0; _timerSeconds = _timerMode == "Pomodoro" ? 25 * 60 : 5 * 60; UpdateTimerVisuals(); }

        private void UpdateTimerVisuals()
        {
            if (_timerDisplay == null || _timerLabel == null || _timerToggleBtn == null) return;
            int totalSec = _timerMode == "Stopwatch" ? _stopwatchSeconds : _timerSeconds;
            _timerDisplay.Text = $"{totalSec / 60:00}:{totalSec % 60:00}";
            _timerLabel.Text = _timerMode switch { "Stopwatch" => _timerRunning ? "Running" : "Stopwatch", "Pomodoro" => _timerRunning ? "Deep focus" : "Pomodoro", _ => _timerRunning ? "Counting down" : "Quick timer" };
            _timerToggleBtn.Content = _timerRunning ? "Pause" : "Start";
            _timerToggleBtn.Background = FrozenBrush(_accentColor);
            _timerToggleBtn.Foreground = _isDark ? DarkBtnInkBrush : Brushes.White;
            NeedsTicksChanged?.Invoke();
        }

        /// <summary>A stopped focus timer has nothing to update, so its clock stands still too.</summary>
        public bool NeedsTicks => _kind switch { WidgetKind.FocusTimer => _timerRunning, WidgetKind.Breathe => _breathing, WidgetKind.Tasks => false, _ => true };
        public event Action? NeedsTicksChanged;

        private double SampleCpuPercent()
        {
            if (!GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user)) return 0.0;
            ulong i = idle.ToUInt64(), k = kernel.ToUInt64(), u = user.ToUInt64();
            if (_prevKernel == 0 && _prevUser == 0) { _prevIdle = i; _prevKernel = k; _prevUser = u; return 0.0; }
            ulong dIdle = i - _prevIdle, dTotal = (k - _prevKernel) + (u - _prevUser);
            _prevIdle = i; _prevKernel = k; _prevUser = u;
            return dTotal == 0 ? 0.0 : Math.Max(0.0, Math.Min(100.0, (1.0 - (double)dIdle / dTotal) * 100.0));
        }

        private static Geometry BuildScallopGeometry(double cx, double cy, double rMid, double rAmp, int lobes, int steps)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                for (int i = 0; i <= steps; i++)
                {
                    double a = (i / (double)steps) * Math.PI * 2.0;
                    double r = rMid + rAmp * Math.Cos(lobes * a);
                    var pt = new Point(cx + r * Math.Sin(a), cy - r * Math.Cos(a));
                    if (i == 0) ctx.BeginFigure(pt, true, true);
                    else ctx.LineTo(pt, true, true);
                }
            }
            geo.Freeze(); return geo;
        }

        private static Geometry BuildArcGeometry(double cx, double cy, double radius, double startDeg, double sweepDeg)
        {
            double s = (startDeg - 90.0) * Math.PI / 180.0;
            double e = (startDeg + Math.Min(359.5, sweepDeg) - 90.0) * Math.PI / 180.0;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(cx + radius * Math.Cos(s), cy + radius * Math.Sin(s)), false, false);
                ctx.ArcTo(new Point(cx + radius * Math.Cos(e), cy + radius * Math.Sin(e)), new Size(radius, radius), 0, sweepDeg > 180.0, SweepDirection.Clockwise, true, false);
            }
            geo.Freeze(); return geo;
        }

        private static Color MixColor(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        private static string GetNotesPath() => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZeroAura", "notes.txt");
        private static string? LoadNotesText() { try { var p = GetNotesPath(); return File.Exists(p) ? File.ReadAllText(p, Encoding.UTF8) : string.Empty; } catch { return null; } }
        private bool _notesSaveFailed;
        private void SaveNotes()
        {
            if (!_notesDirty || _notesBox == null) return;
            try { AtomicFile.WriteAllText(GetNotesPath(), _notesBox.Text); _notesDirty = false; _notesSaveFailed = false; }
            catch (Exception ex) // stays dirty, so the next change tries again
            {
                if (_notesSaveFailed) return; // said once, not after every pause in typing
                _notesSaveFailed = true;
                MessageBox.Show($"Your notes could not be saved. Copy them somewhere safe before closing ZERO AURA.\n\n{ex.Message}", "ZERO AURA", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        public void Dispose()
        {
            DailyData.Changed -= OnDailyChanged;
            // Off the UI thread: it waits for a read that is still running.
            if (_gpuReader.IsValueCreated) System.Threading.Tasks.Task.Run(_gpuReader.Value.Dispose);
            if (_notesSaveTimer != null) { _notesSaveTimer.Stop(); SaveNotes(); _notesSaveTimer = null; }
        }
    }
}
