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
public sealed class AuraFloatingDockWindow : Window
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
    private const int WhMouseLl = 14;
    private const int WmLButtonDown = 0x0201;
    private const int WmRButtonDown = 0x0204;
    private const int WmMButtonDown = 0x0207;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);
    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsllHookStruct { public NativePoint pt; public uint mouseData; public uint flags; public uint time; public IntPtr dwExtraInfo; }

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
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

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
        public BitmapSource? Icon { get; set; }
        public bool IsActive { get; set; }
        public int WindowCount { get; set; } = 1;
    }

    private sealed class BackgroundTrayAppEntry
    {
        public string DisplayName { get; set; } = string.Empty;
        public string ExePath { get; set; } = string.Empty;
        public List<int> Pids { get; set; } = new();
        public BitmapSource? Icon { get; set; }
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
        public bool IsAlwaysActive { get; set; }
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
    private readonly System.Windows.Shapes.Path _qsGlyph;
    private readonly Popup _trayPopup;
    private readonly Border _trayPopupCard;
    private readonly StackPanel _trayPopupAppsList = new();
    private readonly StackPanel _trayPopupBgList = new();
    private IntPtr _mouseHook;
    private LowLevelMouseProc? _mouseHookProc;
    private bool _trayContextMenuOpen;
    private readonly TranslateTransform _entranceShift = new(0, 24);
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _fastEventDebounce;
    private readonly DispatcherTimer _pinDebounceTimer;
    private readonly WindowsTaskbarPinWatcher _pinWatcher;
    private readonly List<IntPtr> _winEventHooks = new();
    private WinEventDelegate? _winEventProc;
    private readonly Action? _onOpenPersonalization;
    private readonly Action? _onRequestQuit;
    private readonly Action<List<AuraDockAppItem>>? _onPinnedAppsChanged;
    private readonly List<DockItemState> _pinnedItems = new();
    private readonly List<DockItemState> _runningItems = new();

    private List<AuraDockAppItem> _pinnedApps;
    private bool _reducedTransparency;
    private bool _replacingNativeTaskbar;
    private bool _autoPauseInGames = true;
    private bool _isDark = true;
    private string _lastUnpinnedSignature = string.Empty;
    private IntPtr _selfHwnd;
    private bool _pointerInside;
    private Point _lastPointerPos;
    private Color _cachedAccentColor;
    private SolidColorBrush? _cachedAccentBrush;

    private static BitmapSource? _cachedAuraIcon;
    private static bool _auraIconSearched;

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
        bool autoPauseInGames = true)
    {
        _pinnedApps = (pinnedApps != null && pinnedApps.Count > 0 ? pinnedApps : AuraTaskbarConfig.CreateDefaultPinnedApps())
            .Select(a => a.Clone()).ToList();
        _replacingNativeTaskbar = replacingNativeTaskbar;
        _onOpenPersonalization = onOpenPersonalization;
        _onPinnedAppsChanged = onPinnedAppsChanged;
        _reducedTransparency = reducedTransparency;
        _onRequestQuit = onRequestQuit;
        _autoPauseInGames = autoPauseInGames;

        Title = "ZERO AURA Floating Dock";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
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
            VerticalAlignment = VerticalAlignment.Center
        };
        _trayButton = MakeCompactTrayIconButton(_trayChevron, "Running apps & tray", isDark: true);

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
        _clockButton.MouseEnter += (_, _) => _clockButton.Background = new SolidColorBrush(Color.FromArgb(_isDark ? (byte)0x1E : (byte)0x14, _isDark ? (byte)255 : (byte)15, _isDark ? (byte)255 : (byte)23, _isDark ? (byte)255 : (byte)42));
        _clockButton.MouseLeave += (_, _) => _clockButton.Background = Brushes.Transparent;
        _clockButton.MouseLeftButtonUp += (_, _) => SendWinChord(VkN);

        _trayPanel.Children.Add(_trayButton);
        _trayPanel.Children.Add(_quickSettingsButton);

        _trayPopupCard = new Border
        {
            Width = 290,
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 10, 10, 10),
            Margin = new Thickness(12, 12, 12, 10)
        };
        _trayPopup = new Popup
        {
            Placement = PlacementMode.Top,
            PlacementTarget = _trayButton,
            VerticalOffset = -8,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
            Child = _trayPopupCard
        };
        _trayPopup.Opened += (_, _) => InstallClickOutsideHook();
        _trayPopup.Closed += (_, _) => UninstallClickOutsideHook();
        _trayPopup.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                _trayPopup.IsOpen = false;
                e.Handled = true;
            }
        };
        _trayButton.MouseLeftButtonUp += (_, _) =>
        {
            if (_trayPopup.IsOpen)
            {
                _trayPopup.IsOpen = false;
            }
            else
            {
                RebuildTrayPopupContent();
                _trayPopup.IsOpen = true;
            }
        };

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

        Content = _outerHost;

        _fastEventDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
        _fastEventDebounce.Tick += (_, _) =>
        {
            _fastEventDebounce.Stop();
            RefreshRunningApps();
            if (_trayPopup.IsOpen) RebuildTrayPopupContent();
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
        };

        SizeChanged += (_, _) => RepositionBottomCenter();

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(2500) };
        _refreshTimer.Tick += (_, _) =>
        {
            _clockText.Text = DateTime.Now.ToString("HH:mm");
            if (_replacingNativeTaskbar)
            {
                EnforceNativeTaskbarHidden();
            }
            SyncWindowsTaskbarPinDelta();
            RefreshRunningApps();
        };

        Loaded += (_, _) =>
        {
            _clockText.Text = DateTime.Now.ToString("HH:mm");
            if (_replacingNativeTaskbar)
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
            _refreshTimer.Stop();
            _fastEventDebounce.Stop();
            _pinDebounceTimer.Stop();
            _trayPopup.IsOpen = false;
            UninstallClickOutsideHook();
            UninstallWinEventHooks();
            _pinWatcher.Dispose();
            DisposeItemStates(_pinnedItems);
            DisposeItemStates(_runningItems);
        };
    }

    private void InstallWinEventHooks()
    {
        if (_winEventHooks.Count > 0) return;
        _winEventProc = OnWinEvent;
        uint flags = WineventOutOfContext | WineventSkipOwnProcess;
        TryAddHook(EventSystemForeground, EventSystemForeground, flags);
        TryAddHook(EventSystemMinimizeStart, EventSystemMinimizeEnd, flags);
        TryAddHook(EventObjectCreate, EventObjectHide, flags);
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

    private void InstallClickOutsideHook()
    {
        if (_mouseHook != IntPtr.Zero) return;
        _mouseHookProc = OnLowLevelMouseEvent;
        IntPtr hMod = GetModuleHandleW(null);
        _mouseHook = SetWindowsHookExW(WhMouseLl, _mouseHookProc, hMod, 0);
    }

    private void UninstallClickOutsideHook()
    {
        if (_mouseHook != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_mouseHook); } catch { }
            _mouseHook = IntPtr.Zero;
        }
        _mouseHookProc = null;
        _trayContextMenuOpen = false;
    }

    private IntPtr OnLowLevelMouseEvent(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _trayPopup.IsOpen && !_trayContextMenuOpen)
        {
            int msg = wParam.ToInt32();
            if (msg == WmLButtonDown || msg == WmRButtonDown || msg == WmMButtonDown)
            {
                var hook = Marshal.PtrToStructure<MsllHookStruct>(lParam);
                int px = hook.pt.X;
                int py = hook.pt.Y;
                if (!IsPointInsideTrayPopupOrButton(px, py))
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_trayPopup.IsOpen && !_trayContextMenuOpen) _trayPopup.IsOpen = false;
                    }));
                }
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private bool IsPointInsideTrayPopupOrButton(int screenX, int screenY)
    {
        try
        {
            if (PresentationSource.FromVisual(_trayPopupCard) is HwndSource src && src.Handle != IntPtr.Zero)
            {
                if (GetWindowRect(src.Handle, out NativeRect pr))
                {
                    if (screenX >= pr.Left && screenX <= pr.Right && screenY >= pr.Top && screenY <= pr.Bottom) return true;
                }
            }
        }
        catch { }

        try
        {
            if (_trayButton.ActualWidth > 0 && _trayButton.ActualHeight > 0)
            {
                Point tl = _trayButton.PointToScreen(new Point(0, 0));
                Point br = _trayButton.PointToScreen(new Point(_trayButton.ActualWidth, _trayButton.ActualHeight));
                if (screenX >= tl.X && screenX <= br.X && screenY >= tl.Y && screenY <= br.Y) return true;
            }
        }
        catch { }

        return false;
    }

    private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        // Strict filter before marshaling to UI Dispatcher (saves idle CPU on noisy shell events).
        if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero || hwnd == _selfHwnd) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (eventType == EventSystemForeground && _trayPopup.IsOpen && !_trayContextMenuOpen)
            {
                GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid != (uint)Process.GetCurrentProcess().Id)
                {
                    _trayPopup.IsOpen = false;
                }
            }
            _fastEventDebounce.Stop();
            _fastEventDebounce.Start();
        }), DispatcherPriority.Background);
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

        var divBrush = new SolidColorBrush(Color.FromArgb(
            _isDark ? (byte)54 : (byte)42,
            _isDark ? (byte)255 : (byte)15,
            _isDark ? (byte)255 : (byte)23,
            _isDark ? (byte)255 : (byte)42));
        _divider.Background = divBrush;
        _trayDivider.Background = divBrush;
        _clockText.Foreground = new SolidColorBrush(ink);
        _trayChevron.Stroke = new SolidColorBrush(ink);
        _qsGlyph.Stroke = new SolidColorBrush(ink);
        _trayButton.ToolTip = MakeCustomToolTip("Running apps & tray", _isDark);
        _quickSettingsButton.ToolTip = MakeCustomToolTip("Quick settings (Win+A)", _isDark);
        _clockButton.ToolTip = MakeCustomToolTip("Notifications & calendar (Win+N)", _isDark);

        _trayPopupCard.Background = MakeGlassFillBrush(_isDark, surface, reducedTransparency);
        _trayPopupCard.BorderBrush = MakeGlassRimBrush(_isDark);
        _trayPopupCard.Effect = MakeDockShadow(_isDark);

        _trayDivider.Visibility = _replacingNativeTaskbar ? Visibility.Visible : Visibility.Collapsed;
        _trayPanel.Visibility = _replacingNativeTaskbar ? Visibility.Visible : Visibility.Collapsed;
        _clockButton.Visibility = _replacingNativeTaskbar ? Visibility.Visible : Visibility.Collapsed;

        RepositionBottomCenter();
        _lastUnpinnedSignature = string.Empty;
        RefreshRunningApps(forceRebuildPinned: true);
    }

    private void RebuildTrayPopupContent()
    {
        Color ink = TryFindResource("AuraInkPrimaryColor") is Color ik ? ik : Color.FromRgb(0xF5, 0xF7, 0xFB);
        Color muted = TryFindResource("AuraInkSecondaryColor") is Color mk ? mk : Color.FromRgb(0xB4, 0xBE, 0xCE);
        Color divColor = _isDark ? Color.FromArgb(44, 255, 255, 255) : Color.FromArgb(30, 15, 23, 42);
        Color hoverBg = _isDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(18, 15, 23, 42);

        var root = new StackPanel();
        root.Children.Add(new TextBlock
        {
            Text = "Running apps & tray",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(muted),
            Margin = new Thickness(6, 2, 6, 8)
        });

        _trayPopupAppsList.Children.Clear();
        var running = EnumerateGroupedRunningWindows();
        if (running.Count == 0)
        {
            _trayPopupAppsList.Children.Add(new TextBlock
            {
                Text = "No open background windows",
                FontSize = 12,
                Foreground = new SolidColorBrush(muted),
                Margin = new Thickness(6, 4, 6, 6)
            });
        }
        else
        {
            foreach (var app in running.Take(10))
            {
                IntPtr hwnd = app.Hwnd;
                uint appPid = app.Pid;
                string exePath = app.ExePath;
                var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var menu = new ContextMenu();
                menu.Opened += (_, _) => _trayContextMenuOpen = true;
                menu.Closed += (_, _) => _trayContextMenuOpen = false;

                var focusMi = new MenuItem { Header = "Focus window" };
                focusMi.Click += (_, _) => { _trayPopup.IsOpen = false; ToggleFocusWindow(hwnd); };
                menu.Items.Add(focusMi);

                var minMi = new MenuItem { Header = "Minimize" };
                minMi.Click += (_, _) => { ShowWindow(hwnd, SwMinimize); };
                menu.Items.Add(minMi);

                menu.Items.Add(new Separator());

                var closeMi = new MenuItem { Header = "Close window" };
                closeMi.Click += (_, _) =>
                {
                    PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                    _fastEventDebounce.Stop();
                    _fastEventDebounce.Start();
                };
                menu.Items.Add(closeMi);

                var killMi = new MenuItem { Header = "End task" };
                killMi.Click += (_, _) =>
                {
                    try { using var p = Process.GetProcessById((int)appPid); p.Kill(); } catch { }
                    _fastEventDebounce.Stop();
                    _fastEventDebounce.Start();
                };
                menu.Items.Add(killMi);

                if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                {
                    var locMi = new MenuItem { Header = "Open file location" };
                    locMi.Click += (_, _) =>
                    {
                        _trayPopup.IsOpen = false;
                        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{exePath}\"") { UseShellExecute = true }); } catch { }
                    };
                    menu.Items.Add(locMi);
                }

                var focusBtn = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(6, 5, 6, 5),
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    ContextMenu = menu
                };
                var info = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var iconEl = app.Icon != null
                    ? (UIElement)new Image { Source = app.Icon, Width = 18, Height = 18, Margin = new Thickness(0, 0, 9, 0) }
                    : new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(hoverBg), Margin = new Thickness(0, 0, 9, 0) };
                info.Children.Add(iconEl);
                info.Children.Add(new TextBlock
                {
                    Text = app.WindowCount > 1 ? $"{app.Title} ({app.WindowCount})" : app.Title,
                    FontSize = 12.2,
                    Foreground = new SolidColorBrush(ink),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 190,
                    VerticalAlignment = VerticalAlignment.Center
                });
                focusBtn.Child = info;
                focusBtn.MouseEnter += (_, _) => focusBtn.Background = new SolidColorBrush(hoverBg);
                focusBtn.MouseLeave += (_, _) => focusBtn.Background = Brushes.Transparent;
                focusBtn.MouseLeftButtonUp += (_, _) =>
                {
                    _trayPopup.IsOpen = false;
                    ToggleFocusWindow(hwnd);
                };
                row.Children.Add(focusBtn);

                var closeBtn = new Border
                {
                    Width = 24,
                    Height = 24,
                    CornerRadius = new CornerRadius(6),
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 0, 0),
                    ToolTip = "Close window",
                    Child = new TextBlock
                    {
                        Text = "×",
                        FontSize = 14,
                        Foreground = new SolidColorBrush(muted),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, -1, 0, 0)
                    }
                };
                closeBtn.MouseEnter += (_, _) => closeBtn.Background = new SolidColorBrush(Color.FromArgb(65, 224, 90, 90));
                closeBtn.MouseLeave += (_, _) => closeBtn.Background = Brushes.Transparent;
                closeBtn.MouseLeftButtonUp += (_, _) =>
                {
                    PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                    _fastEventDebounce.Stop();
                    _fastEventDebounce.Start();
                };
                Grid.SetColumn(closeBtn, 1);
                row.Children.Add(closeBtn);

                _trayPopupAppsList.Children.Add(row);
            }
        }

        var bgApps = EnumerateBackgroundTrayApps(running);
        _trayPopupBgList.Children.Clear();
        var bodyStack = new StackPanel();
        bodyStack.Children.Add(_trayPopupAppsList);

        if (bgApps.Count > 0)
        {
            bodyStack.Children.Add(new TextBlock
            {
                Text = "Background tray apps",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(muted),
                Margin = new Thickness(6, 10, 6, 4)
            });

            foreach (var bg in bgApps.Take(10))
            {
                string exePath = bg.ExePath;
                var pids = bg.Pids.ToList();
                var bgRow = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                bgRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                bgRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var bgMenu = new ContextMenu();
                bgMenu.Opened += (_, _) => _trayContextMenuOpen = true;
                bgMenu.Closed += (_, _) => _trayContextMenuOpen = false;

                var openMi = new MenuItem { Header = "Open app" };
                openMi.Click += (_, _) =>
                {
                    _trayPopup.IsOpen = false;
                    try { Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true }); } catch { }
                };
                bgMenu.Items.Add(openMi);

                var quitMi = new MenuItem { Header = "Quit app" };
                quitMi.Click += (_, _) =>
                {
                    QuitBackgroundApp(pids, force: false);
                    _fastEventDebounce.Stop();
                    _fastEventDebounce.Start();
                };
                bgMenu.Items.Add(quitMi);

                var endMi = new MenuItem { Header = "End task" };
                endMi.Click += (_, _) =>
                {
                    QuitBackgroundApp(pids, force: true);
                    _fastEventDebounce.Stop();
                    _fastEventDebounce.Start();
                };
                bgMenu.Items.Add(endMi);

                var bgLocMi = new MenuItem { Header = "Open file location" };
                bgLocMi.Click += (_, _) =>
                {
                    _trayPopup.IsOpen = false;
                    try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{exePath}\"") { UseShellExecute = true }); } catch { }
                };
                bgMenu.Items.Add(bgLocMi);

                var bgBtn = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(6, 5, 6, 5),
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    ContextMenu = bgMenu
                };
                var bgInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var bgIconEl = bg.Icon != null
                    ? (UIElement)new Image { Source = bg.Icon, Width = 18, Height = 18, Margin = new Thickness(0, 0, 9, 0) }
                    : new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(hoverBg), Margin = new Thickness(0, 0, 9, 0) };
                bgInfo.Children.Add(bgIconEl);
                bgInfo.Children.Add(new TextBlock
                {
                    Text = bg.DisplayName,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(ink),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 190,
                    VerticalAlignment = VerticalAlignment.Center
                });
                bgBtn.Child = bgInfo;
                bgBtn.MouseEnter += (_, _) => bgBtn.Background = new SolidColorBrush(hoverBg);
                bgBtn.MouseLeave += (_, _) => bgBtn.Background = Brushes.Transparent;
                bgBtn.MouseLeftButtonUp += (_, _) =>
                {
                    _trayPopup.IsOpen = false;
                    try { Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true }); } catch { }
                };
                bgRow.Children.Add(bgBtn);

                var bgCloseBtn = new Border
                {
                    Width = 24,
                    Height = 24,
                    CornerRadius = new CornerRadius(6),
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 0, 0),
                    ToolTip = "Quit background app",
                    Child = new TextBlock
                    {
                        Text = "×",
                        FontSize = 14,
                        Foreground = new SolidColorBrush(muted),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, -1, 0, 0)
                    }
                };
                bgCloseBtn.MouseEnter += (_, _) => bgCloseBtn.Background = new SolidColorBrush(Color.FromArgb(65, 224, 90, 90));
                bgCloseBtn.MouseLeave += (_, _) => bgCloseBtn.Background = Brushes.Transparent;
                bgCloseBtn.MouseLeftButtonUp += (_, _) =>
                {
                    QuitBackgroundApp(pids, force: false);
                    _fastEventDebounce.Stop();
                    _fastEventDebounce.Start();
                };
                Grid.SetColumn(bgCloseBtn, 1);
                bgRow.Children.Add(bgCloseBtn);

                _trayPopupBgList.Children.Add(bgRow);
            }
            bodyStack.Children.Add(_trayPopupBgList);
        }

        var scroll = new ScrollViewer { MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = bodyStack };
        root.Children.Add(scroll);
        root.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(divColor), Margin = new Thickness(4, 8, 4, 8) });

        var actions = new UniformGrid { Columns = 2 };
        actions.Children.Add(MakeTrayActionButton("Quick settings", ink, hoverBg, () => { _trayPopup.IsOpen = false; SendWinChord(VkA); }));
        actions.Children.Add(MakeTrayActionButton("Hidden tray", ink, hoverBg, () => { _trayPopup.IsOpen = false; SendWinChord(VkB); }));
        actions.Children.Add(MakeTrayActionButton("Task Manager", ink, hoverBg, () =>
        {
            _trayPopup.IsOpen = false;
            try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); } catch { }
        }));
        if (_onRequestQuit != null)
        {
            actions.Children.Add(MakeTrayActionButton("Quit ZERO AURA", Color.FromRgb(0xEB, 0x80, 0x80), hoverBg, () =>
            {
                _trayPopup.IsOpen = false;
                _onRequestQuit();
            }));
        }
        else if (_onOpenPersonalization != null)
        {
            actions.Children.Add(MakeTrayActionButton("Customize dock", ink, hoverBg, () =>
            {
                _trayPopup.IsOpen = false;
                _onOpenPersonalization();
            }));
        }
        root.Children.Add(actions);

        _trayPopupCard.Child = root;
    }

    private static readonly string[] TrayNoiseKeywords = new[]
    {
        "msedgewebview2", "crashpad", "updater", "broker", "host", "helper", "agent",
        "service", "installer", "widget", "webview", "conhost", "dotnet", "node", "python"
    };

    private static List<BackgroundTrayAppEntry> EnumerateBackgroundTrayApps(List<RunningAppEntry> openWindows)
    {
        var openExes = new HashSet<string>(
            openWindows.Where(w => !string.IsNullOrWhiteSpace(w.ExePath)).Select(w => w.ExePath),
            StringComparer.OrdinalIgnoreCase);

        int mySession = Process.GetCurrentProcess().SessionId;
        int myPid = Process.GetCurrentProcess().Id;
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var byExe = new Dictionary<string, BackgroundTrayAppEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id == myPid || proc.SessionId != mySession) continue;
                if (proc.MainWindowHandle != IntPtr.Zero) continue;

                string pName = proc.ProcessName ?? string.Empty;
                if (string.IsNullOrWhiteSpace(pName)) continue;
                if (pName.IndexOf("ZeroAura", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                bool noisy = false;
                for (int i = 0; i < TrayNoiseKeywords.Length; i++)
                {
                    if (pName.IndexOf(TrayNoiseKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        noisy = true;
                        break;
                    }
                }
                if (noisy) continue;

                string exePath = TryGetProcessExePath((uint)proc.Id);
                if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) continue;
                if (!string.IsNullOrWhiteSpace(winDir) && exePath.StartsWith(winDir, StringComparison.OrdinalIgnoreCase)) continue;
                if (openExes.Contains(exePath)) continue;

                if (byExe.TryGetValue(exePath, out var existing))
                {
                    existing.Pids.Add(proc.Id);
                    continue;
                }

                string label = System.IO.Path.GetFileNameWithoutExtension(exePath);
                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(exePath);
                    if (!string.IsNullOrWhiteSpace(vi.FileDescription)) label = vi.FileDescription!.Trim();
                    else if (!string.IsNullOrWhiteSpace(vi.ProductName)) label = vi.ProductName!.Trim();
                }
                catch { }

                byExe[exePath] = new BackgroundTrayAppEntry
                {
                    DisplayName = label,
                    ExePath = exePath,
                    Pids = new List<int> { proc.Id },
                    Icon = NativeStockIconExtractor.GetFileIcon(exePath)
                };
            }
            catch { }
            finally { try { proc.Dispose(); } catch { } }
        }

        return byExe.Values.OrderBy(b => b.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void QuitBackgroundApp(List<int> pids, bool force)
    {
        if (pids == null || pids.Count == 0) return;
        if (!force)
        {
            var pidSet = new HashSet<int>(pids);
            bool sentClose = false;
            EnumWindows((hwnd, _) =>
            {
                GetWindowThreadProcessId(hwnd, out uint wpid);
                if (pidSet.Contains((int)wpid))
                {
                    PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                    sentClose = true;
                }
                return true;
            }, IntPtr.Zero);
            if (sentClose) return;
        }

        foreach (int pid in pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                p.Kill();
            }
            catch { }
        }
    }

    private static Border MakeTrayActionButton(string label, Color fg, Color hoverBg, Action onClick)
    {
        var btn = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(2),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = new TextBlock
            {
                Text = label,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(fg),
                HorizontalAlignment = HorizontalAlignment.Center
            }
        };
        btn.MouseEnter += (_, _) => btn.Background = new SolidColorBrush(hoverBg);
        btn.MouseLeave += (_, _) => btn.Background = Brushes.Transparent;
        btn.MouseLeftButtonUp += (_, _) => onClick();
        return btn;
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
        btn.MouseEnter += (_, _) => btn.Background = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
        btn.MouseLeave += (_, _) => btn.Background = Brushes.Transparent;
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

    private void RepositionBottomCenter()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        if (_replacingNativeTaskbar)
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
        try
        {
            IntPtr primary = FindWindowW("Shell_TrayWnd", null);
            if (primary != IntPtr.Zero && IsWindowVisible(primary)) ShowWindow(primary, SwHide);

            IntPtr sec = IntPtr.Zero;
            while ((sec = FindWindowExW(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                if (IsWindowVisible(sec)) ShowWindow(sec, SwHide);
            }
        }
        catch { }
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

        var items = EnumerateAllDockItems().ToList();
        foreach (var item in items)
        {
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

        foreach (var item in items)
        {
            bool shouldHover = ReferenceEquals(item, closestItem) && closestDist <= HoverHitRadius;
            SetItemHoverPill(item, shouldHover);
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
            new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(hovered ? 100 : 120))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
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

        var startItem = MakeDockIconButton(
            "Start", MakeWindows11StartLogo(), false,
            () =>
            {
                keybd_event(VkLwin, 0, 0, UIntPtr.Zero);
                keybd_event(VkLwin, 0, KeyEventFKeyUp, UIntPtr.Zero);
            },
            isDark: _isDark, menu: MakeCustomizeMenu());
        startItem.IsPinnedItem = true;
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
            menu.Opened += (_, _) => closeRunning.Visibility = (btnRef != null && btnRef.MatchedRunningHwnd != IntPtr.Zero) ? Visibility.Visible : Visibility.Collapsed;
            menu.Items.Add(closeRunning);

            var unpin = new MenuItem { Header = $"Unpin {app.Name}" };
            unpin.Click += (_, _) =>
            {
                _pinnedApps.RemoveAt(idx);
                NotifyPinnedChanged();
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
            _pinnedItems.Add(btnRef);
            _pinnedPanel.Children.Add(btnRef.Slot);
        }

        if (_onOpenPersonalization != null)
        {
            var auraItem = MakeDockIconButton(
                "ZERO AURA", MakeAuraBrandTile(_isDark), true,
                _onOpenPersonalization, dotColor: accent, isDark: _isDark, menu: MakeCustomizeMenu());
            auraItem.IsPinnedItem = true;
            auraItem.IsAlwaysActive = true;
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
            if (Visibility == Visibility.Visible) Visibility = Visibility.Hidden;
            return;
        }
        if (Visibility != Visibility.Visible) Visibility = Visibility.Visible;
        if (_selfHwnd != IntPtr.Zero)
        {
            SetWindowPos(_selfHwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }

        var allGrouped = EnumerateGroupedRunningWindows();
        var pinnedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _pinnedApps)
        {
            string k = GetNormalizedExeKey(p.TargetPath);
            if (!string.IsNullOrEmpty(k)) pinnedKeys.Add(k);
        }
        if (pinnedKeys.Contains("wt")) pinnedKeys.Add("windowsterminal");
        if (pinnedKeys.Contains("windowsterminal")) pinnedKeys.Add("wt");

        var runningByExe = new Dictionary<string, RunningAppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in allGrouped)
        {
            if (!string.IsNullOrEmpty(g.ExeKey) && !runningByExe.ContainsKey(g.ExeKey))
            {
                runningByExe[g.ExeKey] = g;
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

        var unpinnedRunning = allGrouped.Where(e => string.IsNullOrEmpty(e.ExeKey) || !pinnedKeys.Contains(e.ExeKey)).ToList();
        string unpinnedSig = string.Join("|", unpinnedRunning.Select(e => $"{e.ExeKey}:{e.Hwnd}:{(e.IsActive ? 1 : 0)}:{e.WindowCount}"));
        if (!forceRebuildPinned && unpinnedSig == _lastUnpinnedSignature) return;
        _lastUnpinnedSignature = unpinnedSig;

        DisposeItemStates(_runningItems);
        _runningPanel.Children.Clear();
        _divider.Visibility = unpinnedRunning.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var entry in unpinnedRunning.Take(10))
        {
            var icon = entry.Icon != null ? MakeImageIcon(entry.Icon) : MakeImageIcon(NativeStockIconExtractor.GetStockIcon("explorer"));
            var hwnd = entry.Hwnd;

            var menu = new ContextMenu();
            if (!string.IsNullOrWhiteSpace(entry.ExePath) && File.Exists(entry.ExePath))
            {
                string exe = entry.ExePath;
                string appName = System.IO.Path.GetFileNameWithoutExtension(exe);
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
            menu.Items.Add(closeItem);

            string tip = entry.WindowCount > 1 ? $"{entry.Title} ({entry.WindowCount} windows)" : entry.Title;
            var btn = MakeDockIconButton(tip, icon, true, () => ToggleFocusWindow(hwnd), isHighlighted: entry.IsActive, dotColor: accent, isDark: _isDark, menu: menu);
            btn.ExeKey = entry.ExeKey;
            btn.MatchedRunningHwnd = hwnd;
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
            if (item.IsAlwaysActive)
            {
                item.ActiveDot.Opacity = 1.0;
                item.ActiveDot.Width = 4;
                item.ActiveDot.Background = accentBrush;
                continue;
            }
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

    private List<RunningAppEntry> EnumerateGroupedRunningWindows()
    {
        var raw = new List<RunningAppEntry>();
        IntPtr fg = GetForegroundWindow();
        int selfPid = Process.GetCurrentProcess().Id;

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
            if (pid == (uint)selfPid) return true;

            string exePath = TryGetProcessExePath(pid);
            string exeKey = GetNormalizedExeKey(exePath);

            raw.Add(new RunningAppEntry
            {
                Hwnd = hwnd,
                Pid = pid,
                Title = title,
                ExePath = exePath,
                ExeKey = exeKey,
                Icon = TryGetWindowIcon(hwnd),
                IsActive = hwnd == fg
            });
            return true;
        }, IntPtr.Zero);

        var grouped = new List<RunningAppEntry>();
        var seen = new Dictionary<string, RunningAppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in raw)
        {
            string groupKey = !string.IsNullOrEmpty(entry.ExePath)
                ? entry.ExePath.ToLowerInvariant()
                : $"pid:{entry.Pid}";

            if (seen.TryGetValue(groupKey, out var existing))
            {
                existing.WindowCount++;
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
        if (t.Equals("ms-settings:", StringComparison.OrdinalIgnoreCase)) return "systemsettings";
        if (t.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string aumid = t.Substring(AppsFolderPrefix.Length);
            int bang = aumid.IndexOf('!');
            string pkg = bang >= 0 ? aumid.Substring(0, bang) : aumid;
            return pkg.ToLowerInvariant();
        }
        try
        {
            if (t.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(t))
            {
                string? resolved = NativeStockIconExtractor.ResolveShortcutTargetPath(t);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    string resName = System.IO.Path.GetFileNameWithoutExtension(resolved);
                    if (!string.IsNullOrWhiteSpace(resName)) return resName.ToLowerInvariant();
                }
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
                Process.Start(new ProcessStartInfo("explorer.exe", app.TargetPath) { UseShellExecute = true });
                return;
            }
            if (app.TargetPath.Equals("wt.exe", StringComparison.OrdinalIgnoreCase))
            {
                try { Process.Start(new ProcessStartInfo("wt.exe", app.Arguments ?? string.Empty) { UseShellExecute = true }); return; }
                catch { Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = true }); return; }
            }
            Process.Start(new ProcessStartInfo(app.TargetPath, app.Arguments ?? string.Empty) { UseShellExecute = true });
        }
        catch { }
    }

    private static void ToggleFocusWindow(IntPtr hwnd)
    {
        try
        {
            if (GetForegroundWindow() == hwnd && !IsIconic(hwnd)) ShowWindow(hwnd, SwMinimize);
            else { if (IsIconic(hwnd)) ShowWindow(hwnd, SwRestore); SetForegroundWindow(hwnd); }
        }
        catch { }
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
            BorderBrush = new SolidColorBrush(isDark ? Color.FromArgb(62, 255, 255, 255) : Color.FromArgb(36, 15, 23, 42)),
            Background = new SolidColorBrush(isDark ? Color.FromArgb(236, 0x1A, 0x1E, 0x28) : Color.FromArgb(242, 0xFF, 0xFF, 0xFF)),
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 10,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = isDark ? 0.34 : 0.14,
                RenderingBias = RenderingBias.Quality
            },
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(isDark ? Color.FromRgb(0xF5, 0xF7, 0xFB) : Color.FromRgb(0x0F, 0x17, 0x2A))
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
            Background = new SolidColorBrush(isDark ? Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x14, 0x0F, 0x17, 0x2A)),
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
            Background = new SolidColorBrush(dotColor ?? Color.FromRgb(0x82, 0xAC, 0xD9)),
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
        trayPanel.Children.Add(MakeCompactTrayIconButton(chev, "Running apps & tray", isDark));
        trayPanel.Children.Add(MakeCompactTrayIconButton(qs, "Quick settings (Win+A)", isDark));

        var clk = new TextBlock
        {
            Text = DateTime.Now.ToString("HH:mm"),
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
                Text = "Floating Dock 1:1 close-up (tray popover, quick settings, clickable clock, 60ms instant app refresh)",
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
