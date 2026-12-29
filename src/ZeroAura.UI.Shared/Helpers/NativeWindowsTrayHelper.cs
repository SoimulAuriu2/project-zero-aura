using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Opens and positions the real, populated native Windows 11 system tray overflow flyout
/// (TopLevelWindowForOverflowXamlIsland) right above the Floating Dock chevron with ZERO
/// white taskbar flash. Keeps Shell_TrayWnd clipped to a 0x0 region via SetWindowRgn so
/// Explorer never paints pixels of the native taskbar while Win+B + Enter wakes the real flyout.
/// </summary>
public static class NativeWindowsTrayHelper
{
    private const string OverflowClassWin11 = "TopLevelWindowForOverflowXamlIsland";
    private const string OverflowClassLegacy = "NotifyIconOverflowWindow";
    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;
    private const int SwShow = 5;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint WmSettingChange = 0x001A;
    private const ushort VkLwin = 0x5B;
    private const ushort VkB = 0x42;
    private const ushort VkReturn = 0x0D;
    private const ushort VkEscape = 0x1B;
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

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, [MarshalAs(UnmanagedType.Bool)] bool bRedraw);

    [DllImport("user32.dll")]
    private static extern int GetWindowRgnBox(IntPtr hWnd, out NativeRect lprc);

    /// <summary>True while the window is cut down to nothing (NULLREGION).</summary>
    public static bool IsClipped(IntPtr hwnd) => GetWindowRgnBox(hwnd, out _) == 1;

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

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

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    /// <summary>
    /// Clips Shell_TrayWnd to a 0x0 region and keeps it alive with SW_SHOWNOACTIVATE so
    /// Explorer never flashes a single white pixel while Win+B + Enter wakes the real flyout.
    /// Secondary taskbars are clipped and hidden.
    /// </summary>
    public static void HideNativeTaskbarClipped()
    {
        try
        {
            IntPtr primary = FindWindowW("Shell_TrayWnd", null);
            if (primary != IntPtr.Zero)
            {
                ClipWindowToEmptyRegion(primary);
                ShowWindow(primary, SwShowNoActivate);
            }

            IntPtr sec = IntPtr.Zero;
            while ((sec = FindWindowExW(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                ClipWindowToEmptyRegion(sec);
                ShowWindow(sec, SwHide);
            }
        }
        catch { }
    }

    private static void ClipWindowToEmptyRegion(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        IntPtr rgn = CreateRectRgn(0, 0, 0, 0);
        if (rgn == IntPtr.Zero) return;
        // On success the OS owns the region handle; delete only when SetWindowRgn fails.
        if (SetWindowRgn(hwnd, rgn, true) == 0)
        {
            DeleteObject(rgn);
        }
    }

    /// <summary>
    /// Restores the native Windows primary and secondary taskbars immediately.
    /// Always clears any 0x0 clip region FIRST. The auto-hide setting is restored by WindowsShellNotifier, which remembers it.
    /// </summary>
    public static void RestoreNativeTaskbar()
    {
        try
        {
            IntPtr primary = FindWindowW("Shell_TrayWnd", null);
            if (primary != IntPtr.Zero)
            {
                SetWindowRgn(primary, IntPtr.Zero, true);
            }

            if (primary != IntPtr.Zero)
            {
                ShowWindow(primary, SwShowNoActivate);
                ShowWindow(primary, SwShow);
                SetWindowPos(primary, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow | SwpNoActivate);
            }

            IntPtr sec = IntPtr.Zero;
            while ((sec = FindWindowExW(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                SetWindowRgn(sec, IntPtr.Zero, true);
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
    /// Toggles the real, populated Windows 11 system tray overflow flyout off the UI thread.
    /// Closing sends VK_ESCAPE so Explorer cleanly collapses its internal XAML flyout state.
    /// Opening keeps Shell_TrayWnd clipped to 0x0 pixels (zero white flash), tries UIA first
    /// (instant when taskbar is not auto-hidden), and uses Win+B + Enter to wake the real flyout.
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
                    SendEscape();
                    Thread.Sleep(40);
                    IntPtr stillOv = FindOverflowWindow();
                    if (stillOv != IntPtr.Zero && IsWindowVisible(stillOv))
                    {
                        ShowWindow(stillOv, SwHide);
                    }
                    onStateChanged(false);
                    return;
                }

                setTaskbarGuard(true);
                try
                {
                    if (dockHidesNativeTaskbar)
                    {
                        HideNativeTaskbarClipped();
                    }

                    IntPtr shellTray = FindWindowW("Shell_TrayWnd", null);
                    bool invoked = TryInvokeTrayChevronUia(shellTray);

                    IntPtr ov = IntPtr.Zero;
                    if (invoked)
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            Thread.Sleep(30);
                            ov = FindOverflowWindow();
                            if (ov != IntPtr.Zero && IsWindowVisible(ov)) break;
                        }
                    }

                    if (ov == IntPtr.Zero || !IsWindowVisible(ov))
                    {
                        SendWinBThenEnter();
                        for (int i = 0; i < 18; i++)
                        {
                            Thread.Sleep(25);
                            ov = FindOverflowWindow();
                            if (ov != IntPtr.Zero && IsWindowVisible(ov)) break;
                        }
                    }

                    if (ov != IntPtr.Zero && IsWindowVisible(ov))
                    {
                        Thread.Sleep(25);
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
                    if (dockHidesNativeTaskbar)
                    {
                        HideNativeTaskbarClipped();
                    }
                    setTaskbarGuard(false);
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

    /// <summary>True while key presses go to the taskbar or its flyout, not to the user's app.</summary>
    private static bool IsTaskbarFocused()
    {
        var sb = new StringBuilder(64);
        return GetClassNameW(GetForegroundWindow(), sb, sb.Capacity) > 0 &&
               sb.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or OverflowClassWin11 or OverflowClassLegacy;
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
            Thread.Sleep(130);
            for (int i = 0; i < 10 && !IsTaskbarFocused(); i++) Thread.Sleep(30);
            if (!IsTaskbarFocused()) return;
            var enter = new[]
            {
                MakeKey(VkReturn, up: false),
                MakeKey(VkReturn, up: true)
            };
            SendInput((uint)enter.Length, enter, Marshal.SizeOf<Input>());
        }
        catch { }
    }

    private static void SendEscape()
    {
        if (!IsTaskbarFocused()) return;
        try
        {
            var esc = new[]
            {
                MakeKey(VkEscape, up: false),
                MakeKey(VkEscape, up: true)
            };
            SendInput((uint)esc.Length, esc, Marshal.SizeOf<Input>());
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

    public static void PositionOverflowAboveChevron(IntPtr ov, Point chevronCenterPx, int dockTopPx)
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

            if (x == rc.Left && y == rc.Top) return; // Moving it reports a move, which leads back here.
            SetWindowPos(ov, HwndTopmost, x, y, 0, 0, SwpNoSize | SwpNoActivate);
        }
        catch { }
    }
}
