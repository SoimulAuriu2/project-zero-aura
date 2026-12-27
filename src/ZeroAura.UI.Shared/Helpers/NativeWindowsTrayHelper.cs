using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Opens and positions the exact native Windows 11 system tray overflow window
/// (TopLevelWindowForOverflowXamlIsland) right above the Floating Dock chevron.
/// Fast path shows the existing overflow directly without EVER touching Shell_TrayWnd
/// (eliminating the white taskbar flash). Cold-start bootstrap makes Shell_TrayWnd
/// temporarily layered/transparent (alpha=0) and always restores its original style in finally.
/// </summary>
public static class NativeWindowsTrayHelper
{
    private const string OverflowClassWin11 = "TopLevelWindowForOverflowXamlIsland";
    private const string OverflowClassLegacy = "NotifyIconOverflowWindow";
    private const int GwlExStyle = -20;
    private const long WsExLayered = 0x00080000L;
    private const uint LwaAlpha = 0x02;
    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;
    private const int SwShow = 5;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint AbmSetState = 0x0000000A;
    private const int AbsAlwaysOnTop = 0x00000002;
    private const uint WmSettingChange = 0x001A;
    private const ushort VkLwin = 0x5B;
    private const ushort VkB = 0x42;
    private const ushort VkReturn = 0x0D;
    private const uint InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;

    private static readonly IntPtr HwndTopmost = new(-1);
    private static int _toggleInFlight;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public int rcLeft;
        public int rcTop;
        public int rcRight;
        public int rcBottom;
        public IntPtr lParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KeybdInput ki;
        [FieldOffset(0)] public MouseInput mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeybdInput
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowExW(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SendNotifyMessageW(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam);

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint dwMessage, ref AppBarData pData);

    /// <summary>
    /// Restores the native Windows primary and secondary taskbars immediately.
    /// Allocation-free and safe to call during shutdown or crash recovery.
    /// </summary>
    public static void RestoreNativeTaskbar()
    {
        try
        {
            IntPtr primary = FindWindowW("Shell_TrayWnd", null);
            var abd = new AppBarData
            {
                cbSize = Marshal.SizeOf<AppBarData>(),
                hWnd = primary,
                lParam = new IntPtr(AbsAlwaysOnTop)
            };
            SHAppBarMessage(AbmSetState, ref abd);

            if (primary != IntPtr.Zero)
            {
                ShowWindow(primary, SwShowNoActivate);
                ShowWindow(primary, SwShow);
                SetWindowPos(primary, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow | SwpNoActivate);
            }

            IntPtr sec = IntPtr.Zero;
            while ((sec = FindWindowExW(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                ShowWindow(sec, SwShowNoActivate);
                ShowWindow(sec, SwShow);
                SetWindowPos(sec, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow | SwpNoActivate);
            }

            SendNotifyMessageW(new IntPtr(0xFFFF), WmSettingChange, UIntPtr.Zero, "TraySettings");
        }
        catch { }
    }

    public static IntPtr FindOverflowWindow()
    {
        IntPtr found = IntPtr.Zero;
        try
        {
            EnumWindows((h, _) =>
            {
                var sb = new StringBuilder(64);
                if (GetClassNameW(h, sb, sb.Capacity) > 0)
                {
                    string cls = sb.ToString();
                    if (string.Equals(cls, OverflowClassWin11, StringComparison.Ordinal) ||
                        string.Equals(cls, OverflowClassLegacy, StringComparison.Ordinal))
                    {
                        found = h;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return found;
    }

    public static bool IsOverflowVisible()
    {
        IntPtr ov = FindOverflowWindow();
        return ov != IntPtr.Zero && IsWindowVisible(ov);
    }

    /// <summary>
    /// Toggles the real Windows 11 system tray overflow flyout off the UI thread.
    /// Zero-flash fast path shows existing TopLevelWindowForOverflowXamlIsland directly
    /// without ever showing Shell_TrayWnd. Cold-start bootstrap keeps Shell_TrayWnd
    /// layered at alpha=0 and always restores its original extended style in finally.
    /// </summary>
    public static Task ToggleOverflowAsync(
        Point chevronCenterPx,
        int dockTopPx,
        bool dockHidesNativeTaskbar,
        bool wasAlreadyOpen,
        Action<bool> setTaskbarGuard,
        Action<bool> onStateChanged)
    {
        if (Interlocked.CompareExchange(ref _toggleInFlight, 1, 0) != 0)
        {
            return Task.CompletedTask;
        }

        return Task.Run(() =>
        {
            try
            {
                IntPtr existingOv = FindOverflowWindow();
                if (wasAlreadyOpen || (existingOv != IntPtr.Zero && IsWindowVisible(existingOv)))
                {
                    if (existingOv != IntPtr.Zero) ShowWindow(existingOv, SwHide);
                    onStateChanged(false);
                    return;
                }

                // FAST PATH (99.9% of clicks): Show existing overflow directly — ZERO touch on Shell_TrayWnd, ZERO white flash!
                if (existingOv != IntPtr.Zero)
                {
                    PositionOverflowAboveChevron(existingOv, chevronCenterPx, dockTopPx);
                    ShowWindow(existingOv, SwShow);
                    SetWindowPos(existingOv, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
                    SetForegroundWindow(existingOv);
                    if (IsWindowVisible(existingOv))
                    {
                        onStateChanged(true);
                        return;
                    }
                }

                // COLD-START PATH: Only on very first click after boot before Explorer creates the overflow XAML island.
                IntPtr shellTray = FindWindowW("Shell_TrayWnd", null);
                bool wasHidden = shellTray != IntPtr.Zero && !IsWindowVisible(shellTray);
                IntPtr origEx = IntPtr.Zero;
                bool madeLayered = false;

                if (wasHidden)
                {
                    setTaskbarGuard(true);
                    origEx = GetWindowLongPtr64(shellTray, GwlExStyle);
                    long exVal = origEx.ToInt64();
                    if ((exVal & WsExLayered) == 0)
                    {
                        SetWindowLongPtr64(shellTray, GwlExStyle, new IntPtr(exVal | WsExLayered));
                        madeLayered = true;
                    }
                    SetLayeredWindowAttributes(shellTray, 0, 0, LwaAlpha);
                    ShowWindow(shellTray, SwShowNoActivate);
                    Thread.Sleep(35);
                }

                try
                {
                    bool invoked = TryInvokeTrayChevronUia(shellTray);
                    if (!invoked)
                    {
                        SendWinBThenEnter();
                    }

                    IntPtr ov = IntPtr.Zero;
                    for (int i = 0; i < 16; i++)
                    {
                        Thread.Sleep(25);
                        ov = FindOverflowWindow();
                        if (ov != IntPtr.Zero && IsWindowVisible(ov)) break;
                    }

                    if (ov != IntPtr.Zero && IsWindowVisible(ov))
                    {
                        PositionOverflowAboveChevron(ov, chevronCenterPx, dockTopPx);
                        SetForegroundWindow(ov);
                        onStateChanged(true);
                    }
                    else
                    {
                        onStateChanged(false);
                    }
                }
                finally
                {
                    if (wasHidden)
                    {
                        if (dockHidesNativeTaskbar) HideShellTrayOnly();
                        if (madeLayered)
                        {
                            SetWindowLongPtr64(shellTray, GwlExStyle, origEx);
                        }
                        setTaskbarGuard(false);
                    }
                }
            }
            catch
            {
                setTaskbarGuard(false);
                onStateChanged(false);
            }
            finally
            {
                Interlocked.Exchange(ref _toggleInFlight, 0);
            }
        });
    }

    private static void HideShellTrayOnly()
    {
        try
        {
            IntPtr primary = FindWindowW("Shell_TrayWnd", null);
            if (primary != IntPtr.Zero) ShowWindow(primary, SwHide);
            IntPtr sec = IntPtr.Zero;
            while ((sec = FindWindowExW(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                ShowWindow(sec, SwHide);
            }
        }
        catch { }
    }

    private static bool TryInvokeTrayChevronUia(IntPtr shellTray)
    {
        if (shellTray == IntPtr.Zero) return false;
        try
        {
            var root = AutomationElement.FromHandle(shellTray);
            if (root == null) return false;

            var cond = new AndCondition(
                new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayIcon"),
                new PropertyCondition(AutomationElement.ClassNameProperty, "SystemTray.NormalButton"));
            var buttons = root.FindAll(TreeScope.Descendants, cond);
            foreach (AutomationElement btn in buttons)
            {
                string name = string.Empty;
                try { name = btn.Current.Name ?? string.Empty; } catch { }
                if (name.IndexOf("Hidden", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Overflow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Chevron", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("ascunse", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (btn.TryGetCurrentPattern(InvokePattern.Pattern, out object pattern) && pattern is InvokePattern inv)
                    {
                        inv.Invoke();
                        return true;
                    }
                }
            }

            if (buttons.Count > 0)
            {
                AutomationElement first = buttons[0];
                if (first.TryGetCurrentPattern(InvokePattern.Pattern, out object pattern) && pattern is InvokePattern inv)
                {
                    inv.Invoke();
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    private static void SendWinBThenEnter()
    {
        try
        {
            var chord = new[]
            {
                MakeKey(VkLwin, up: false),
                MakeKey(VkB, up: false),
                MakeKey(VkB, up: true),
                MakeKey(VkLwin, up: true)
            };
            SendInput((uint)chord.Length, chord, Marshal.SizeOf<Input>());
            Thread.Sleep(70);
            var enter = new[]
            {
                MakeKey(VkReturn, up: false),
                MakeKey(VkReturn, up: true)
            };
            SendInput((uint)enter.Length, enter, Marshal.SizeOf<Input>());
        }
        catch { }
    }

    private static Input MakeKey(ushort vk, bool up) => new()
    {
        type = InputKeyboard,
        U = new InputUnion
        {
            ki = new KeybdInput
            {
                wVk = vk,
                dwFlags = up ? KeyEventFKeyUp : 0
            }
        }
    };

    private static void PositionOverflowAboveChevron(IntPtr ov, Point chevronCenterPx, int dockTopPx)
    {
        try
        {
            if (!GetWindowRect(ov, out NativeRect rc)) return;
            int w = Math.Max(1, rc.Right - rc.Left);
            int h = Math.Max(1, rc.Bottom - rc.Top);

            int minX = 8;
            int minY = 8;
            int maxRight = 1920 - 8;
            int maxBottom = 1080 - 8;
            try
            {
                IntPtr hMon = MonitorFromWindow(ov, 2 /* MONITOR_DEFAULTTONEAREST */);
                var mi = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
                if (hMon != IntPtr.Zero && GetMonitorInfoW(hMon, ref mi))
                {
                    minX = mi.rcMonitor.Left + 8;
                    minY = mi.rcMonitor.Top + 8;
                    maxRight = mi.rcMonitor.Right - 8;
                    maxBottom = mi.rcMonitor.Bottom - 8;
                }
            }
            catch { }

            int x = (int)Math.Round(chevronCenterPx.X - w * 0.5);
            int y = dockTopPx - h - 10;

            x = Math.Max(minX, Math.Min(Math.Max(minX, maxRight - w), x));
            y = Math.Max(minY, Math.Min(Math.Max(minY, maxBottom - h), y));

            SetWindowPos(ov, HwndTopmost, x, y, 0, 0, SwpNoSize | SwpNoActivate);
        }
        catch { }
    }
}
