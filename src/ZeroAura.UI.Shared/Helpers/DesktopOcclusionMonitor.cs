using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Event-driven Win32 desktop occlusion monitor using SetWinEventHook (zero polling loop).
/// Detects immediately when any app window, maximized window, or fullscreen game covers a
/// registered desktop widget, pauses its timers/animations, and trims idle working set when
/// all widgets are hidden. Wakes instantaneously when the desktop is revealed (Win+D, minimize, close).
/// </summary>
public sealed class DesktopOcclusionMonitor
{
    private const uint EventSystemForeground = 0x0003;
    private const uint EventSystemSwitchEnd = 0x0015;
    private const uint EventSystemMinimizeStart = 0x0016;
    private const uint EventSystemMinimizeEnd = 0x0017;
    private const uint EventSystemMoveSizeEnd = 0x000B;
    private const uint EventObjectLocationChange = 0x800B;
    private const uint WineventOutOfContext = 0x0000;
    private const uint WineventSkipOwnProcess = 0x0002;

    private const int DwmwaCloaked = 14;
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const long WsCaption = 0x00C00000L;
    private const long WsExToolWindow = 0x00000080L;

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public bool IsEmpty => Width <= 0 || Height <= 0;
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc,
        uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

    private static readonly int CurrentPid = Process.GetCurrentProcess().Id;
    public static DesktopOcclusionMonitor Shared { get; } = new();

    private readonly object _lock = new();
    private readonly Dictionary<IntPtr, Action<bool>> _widgets = new();
    private readonly Dictionary<IntPtr, bool> _lastState = new();
    private readonly HashSet<IntPtr> _backdrops = new(); // watched, but not widgets: never re-ordered or counted as one
    private readonly List<IntPtr> _hooks = new();
    private WinEventDelegate? _hookProc;
    private DispatcherTimer? _debounce;
    private DispatcherTimer? _moveThrottle;
    private Dispatcher? _dispatcher;
    private DateTime _lastTrimUtc = DateTime.MinValue;
    private bool _anyVisible = true;

    public bool AutoPauseInGames { get; set; } = true;
    public bool IsFullscreenActiveCached { get; private set; }

    public bool AnyWidgetVisible
    {
        get { lock (_lock) { return _anyVisible; } }
    }

    public event Action<bool>? VisibilityStatusChanged;

    private DesktopOcclusionMonitor() { }

    public void Register(IntPtr hwnd, Action<bool> onOcclusionChanged, bool isWidget = true)
    {
        if (hwnd == IntPtr.Zero) return;

        bool startHooks;
        lock (_lock)
        {
            _widgets[hwnd] = onOcclusionChanged;
            _lastState[hwnd] = false;
            if (!isWidget) _backdrops.Add(hwnd);
            startHooks = _hooks.Count == 0;
            _dispatcher ??= Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        }

        if (startHooks)
        {
            InstallHooks();
        }

        ScheduleEvaluate(immediate: true);
    }

    public void Unregister(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        bool removeHooks;
        lock (_lock)
        {
            _widgets.Remove(hwnd);
            _lastState.Remove(hwnd);
            _backdrops.Remove(hwnd);
            removeHooks = _widgets.Count == 0;
        }

        if (removeHooks)
        {
            UninstallHooks();
        }
    }

    public void NotifyLayoutChanged() => ScheduleEvaluate(immediate: false);

    private void InstallHooks()
    {
        var disp = _dispatcher ?? Application.Current?.Dispatcher;
        if (disp == null) return;

        disp.BeginInvoke(new Action(() =>
        {
            lock (_lock)
            {
                if (_hooks.Count > 0 || _widgets.Count == 0) return;
                _hookProc = OnWinEvent;
                uint flags = WineventOutOfContext | WineventSkipOwnProcess;

                AddHook(EventSystemForeground, EventSystemForeground, flags);
                AddHook(EventSystemMoveSizeEnd, EventSystemMoveSizeEnd, flags);
                AddHook(EventSystemSwitchEnd, EventSystemSwitchEnd, flags);
                AddHook(EventSystemMinimizeStart, EventSystemMinimizeEnd, flags);
                AddHook(EventObjectLocationChange, EventObjectLocationChange, flags);

                _debounce = new DispatcherTimer(DispatcherPriority.Background, disp)
                {
                    Interval = TimeSpan.FromMilliseconds(35)
                };
                _debounce.Tick += (_, _) =>
                {
                    _debounce?.Stop();
                    EvaluateNow();
                };
                _moveThrottle = new DispatcherTimer(DispatcherPriority.Background, disp)
                {
                    Interval = TimeSpan.FromMilliseconds(120)
                };
                _moveThrottle.Tick += (_, _) =>
                {
                    _moveThrottle?.Stop();
                    EvaluateNow();
                };
            }
        }));
    }

    private void AddHook(uint min, uint max, uint flags)
    {
        if (_hookProc == null) return;
        IntPtr h = SetWinEventHook(min, max, IntPtr.Zero, _hookProc, 0, 0, flags);
        if (h != IntPtr.Zero) _hooks.Add(h);
    }

    private void UninstallHooks()
    {
        lock (_lock)
        {
            _debounce?.Stop();
            _debounce = null;
            _moveThrottle?.Stop();
            _moveThrottle = null;
            foreach (var h in _hooks)
            {
                try { UnhookWinEvent(h); } catch { }
            }
            _hooks.Clear();
            _hookProc = null;
        }
    }

    private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (idObject != 0) return; // OBJID_WINDOW only
        if (eventType == EventObjectLocationChange)
        {
            // Very frequent, and already on the UI thread: evaluate at most once per interval, even while a window keeps moving.
            if (_moveThrottle is { IsEnabled: false } throttle && GetAncestor(hwnd, 2) == hwnd) throttle.Start();
            return;
        }
        bool urgent = eventType == EventSystemForeground ||
                      eventType == EventSystemMinimizeStart ||
                      eventType == EventSystemMinimizeEnd ||
                      eventType == EventSystemSwitchEnd;
        if (urgent) SinkWidgets();
        ScheduleEvaluate(immediate: urgent);
    }

    // A widget only goes to the back when it moves itself, so an app already at the back stayed under it.
    private void SinkWidgets()
    {
        if (IsDesktopClass(GetForegroundWindow())) return; // the raised desktop would cover them
        IntPtr[] handles;
        lock (_lock) handles = _widgets.Keys.Where(h => !_backdrops.Contains(h)).ToArray();
        foreach (var h in handles) SetWindowPos(h, new IntPtr(1), 0, 0, 0, 0, 0x13); // HWND_BOTTOM; no move, size or focus
    }

    private void ScheduleEvaluate(bool immediate)
    {
        var disp = _dispatcher ?? Application.Current?.Dispatcher;
        if (disp == null) return;

        disp.BeginInvoke(new Action(() =>
        {
            if (immediate)
            {
                _debounce?.Stop();
                EvaluateNow();
            }
            else if (_debounce != null)
            {
                _debounce.Stop();
                _debounce.Start();
            }
        }), DispatcherPriority.Send);
    }

    private void EvaluateNow()
    {
        KeyValuePair<IntPtr, Action<bool>>[] snapshot;
        lock (_lock)
        {
            if (_widgets.Count == 0) return;
            snapshot = _widgets.ToArray();
        }

        bool fullscreen = AutoPauseInGames && IsFullscreenAppOrGameActive();
        IsFullscreenActiveCached = fullscreen;
        bool desktopFocused = !fullscreen && IsDesktopClass(GetForegroundWindow());

        List<NativeRect>? occluders = null;
        if (!fullscreen && !desktopFocused)
        {
            var widgetSet = new HashSet<IntPtr>(snapshot.Select(kv => kv.Key));
            occluders = CollectOccluderRects(widgetSet);
        }

        bool anyVisibleNow = false, anythingShown = false;
        foreach (var kv in snapshot)
        {
            IntPtr hwnd = kv.Key;
            bool occluded;
            if (fullscreen)
            {
                occluded = true;
            }
            else if (desktopFocused)
            {
                occluded = false;
            }
            else if (!GetWindowRect(hwnd, out NativeRect wRect) || wRect.IsEmpty)
            {
                occluded = false;
            }
            else
            {
                occluded = ComputeCoveredRatio(wRect, occluders!) >= 0.72;
            }

            if (!occluded)
            {
                anythingShown = true;
                lock (_lock) anyVisibleNow |= !_backdrops.Contains(hwnd);
            }

            bool changed;
            lock (_lock)
            {
                changed = !_lastState.TryGetValue(hwnd, out bool prev) || prev != occluded;
                _lastState[hwnd] = occluded;
            }

            if (changed)
            {
                try { kv.Value(occluded); } catch { }
            }
        }

        bool globalChanged;
        lock (_lock)
        {
            globalChanged = _anyVisible != anyVisibleNow;
            _anyVisible = anyVisibleNow;
        }

        if (globalChanged)
        {
            VisibilityStatusChanged?.Invoke(anyVisibleNow);
        }

        if (!anythingShown && (DateTime.UtcNow - _lastTrimUtc).TotalSeconds >= 15)
        {
            _lastTrimUtc = DateTime.UtcNow;
            TrimWorkingSet();
        }
    }

    /// <summary>Hands memory that isn't being used right now back to Windows.</summary>
    public static void TrimWorkingSet()
    {
        try
        {
            using var proc = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(proc.Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch { }
    }

    private static List<NativeRect> CollectOccluderRects(HashSet<IntPtr> ignoreSet)
    {
        var list = new List<NativeRect>(16);

        EnumWindows((hwnd, _) =>
        {
            if (ignoreSet.Contains(hwnd)) return true;
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;

            // Ignore cloaked UWP/virtual-desktop windows
            if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            {
                return true;
            }

            long ex = GetWindowLongPtr64(hwnd, GwlExStyle).ToInt64();
            if ((ex & WsExToolWindow) != 0) return true;
            if ((ex & 0x20) != 0) return true; // click-through overlays (GPU, game bar) hide nothing

            string cls = GetWindowClass(hwnd);
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow")
            {
                return true;
            }

            // Skip empty/invisible helper windows
            if (!GetWindowRect(hwnd, out NativeRect r) || r.Width < 120 || r.Height < 80)
            {
                return true;
            }

            // Skip our own invisible transition helper if present
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == (uint)CurrentPid && cls.StartsWith("HwndWrapper", StringComparison.Ordinal))
            {
                // Still count our own main Personalization Center window if it covers a widget!
                // Zero Aura widget windows are already excluded by ignoreSet.
            }

            list.Add(r);
            return true;
        }, IntPtr.Zero);

        return list;
    }

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    private static double ComputeCoveredRatio(NativeRect widget, List<NativeRect> occluders)
    {
        double area = (double)widget.Width * widget.Height;
        if (area <= 0) return 0.0;

        // Fast exact check: if any single window covers >= 72%
        // Plus 3x3 sample grid check for multiple overlapping smaller windows
        foreach (var occ in occluders)
        {
            int ix1 = Math.Max(widget.Left, occ.Left);
            int iy1 = Math.Max(widget.Top, occ.Top);
            int ix2 = Math.Min(widget.Right, occ.Right);
            int iy2 = Math.Min(widget.Bottom, occ.Bottom);
            if (ix2 > ix1 && iy2 > iy1)
            {
                double ratio = ((double)(ix2 - ix1) * (iy2 - iy1)) / area;
                if (ratio >= 0.72) return ratio;
            }
        }

        int coveredSamples = 0;
        const int grid = 3;
        for (int gy = 0; gy < grid; gy++)
        {
            int sy = widget.Top + (int)((gy + 0.5) * widget.Height / grid);
            for (int gx = 0; gx < grid; gx++)
            {
                int sx = widget.Left + (int)((gx + 0.5) * widget.Width / grid);
                for (int i = 0; i < occluders.Count; i++)
                {
                    var o = occluders[i];
                    if (sx >= o.Left && sx <= o.Right && sy >= o.Top && sy <= o.Bottom)
                    {
                        coveredSamples++;
                        break;
                    }
                }
            }
        }
        return coveredSamples / (double)(grid * grid);
    }

    private static bool IsDesktopClass(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        string cls = GetWindowClass(hwnd);
        return cls is "Progman" or "WorkerW";
    }

    private static string GetWindowClass(IntPtr hwnd)
    {
        var sb = new StringBuilder(64);
        int len = GetClassNameW(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : string.Empty;
    }

    /// <summary>
    /// Detects genuine exclusive fullscreen apps/games (QUNS_RUNNING_D3D_FULL_SCREEN / PRESENTATION_MODE)
    /// and true borderless-windowed games (no WS_CAPTION) covering the entire monitor.
    /// Never hides the Floating Dock for the desktop, Explorer, or normal maximized apps.
    /// </summary>
    public static bool IsFullscreenAppOrGameActive()
    {
        try
        {
            if (SHQueryUserNotificationState(out int state) == 0)
            {
                if (state == 3 || state == 4) return true;
            }
        }
        catch { }

        try
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || !IsWindowVisible(fg) || IsIconic(fg)) return false;

            string cls = GetWindowClass(fg);
            if (cls is "Progman" or "WorkerW" or "SHELLDLL_DefView" or "SysListView32" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow")
            {
                return false;
            }

            GetWindowThreadProcessId(fg, out uint fgPid);
            if (fgPid == (uint)CurrentPid) return false;

            // Check WS_CAPTION before expensive Process.GetProcessById lookup (skips 99% of normal windows).
            long style = GetWindowLongPtr64(fg, GwlStyle).ToInt64();
            if ((style & WsCaption) == WsCaption)
            {
                return false;
            }

            try
            {
                using var proc = Process.GetProcessById((int)fgPid);
                if (string.Equals(proc.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            catch { }

            if (!GetWindowRect(fg, out NativeRect wr) || wr.IsEmpty) return false;

            const uint MonitorDefaultToNearest = 2;
            IntPtr mon = MonitorFromWindow(fg, MonitorDefaultToNearest);
            if (mon == IntPtr.Zero) return false;

            var mi = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfoW(mon, ref mi)) return false;

            return wr.Left <= mi.rcMonitor.Left + 2 &&
                   wr.Top <= mi.rcMonitor.Top + 2 &&
                   wr.Right >= mi.rcMonitor.Right - 2 &&
                   wr.Bottom >= mi.rcMonitor.Bottom - 2;
        }
        catch { return false; }
    }
}
