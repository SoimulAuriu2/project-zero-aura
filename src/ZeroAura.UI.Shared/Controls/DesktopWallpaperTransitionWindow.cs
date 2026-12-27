using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using ZeroAura.Core.Models;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// Transient, click-through, non-activating overlay positioned directly behind desktop icons
/// (SHELLDLL_DefView inside Progman on Windows 11 24H2/25H2, or sibling WorkerW on earlier builds)
/// to play Hyprland swww-style wallpaper transitions underneath icons with zero persistent daemon.
/// Always detaches from the desktop shell before closing.
/// </summary>
public sealed class DesktopWallpaperTransitionWindow : Window
{
    private const int GwlExStyle = -20;
    private const int GwlStyle = -16;
    private const int WsExTransparent = 0x00000020;
    private const int WsExLayered = 0x00080000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const long WsPopup = 0x80000000L;
    private const long WsChild = 0x40000000L;

    private const uint WmSpawnWorker = 0x052C;
    private const uint SmtoNormal = 0x0000;

    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpFrameChanged = 0x0020;

    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private const uint RdwInvalidate = 0x0001;
    private const uint RdwAllChildren = 0x0080;
    private const uint RdwUpdateNow = 0x0100;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowExW(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    private readonly AuraWallpaperRevealControl _reveal;
    private readonly Window? _ownerRef;
    private bool _attachedToDesktopShell;
    private bool _detached;
    private IntPtr _shellDefView = IntPtr.Zero;

    private DesktopWallpaperTransitionWindow(Window? ownerRef)
    {
        _ownerRef = ownerRef;
        Title = "Zero Aura Wallpaper Transition";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = false;

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _reveal = new AuraWallpaperRevealControl();
        Content = _reveal;

        SourceInitialized += OnSourceInitialized;
        Closing += (_, _) => DetachFromDesktopShell();
        Closed += (_, _) => DetachFromDesktopShell();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            long exStyle = GetWindowLongPtr64(hwnd, GwlExStyle).ToInt64();
            exStyle |= WsExTransparent | WsExLayered | WsExToolWindow | WsExNoActivate;
            SetWindowLongPtr64(hwnd, GwlExStyle, new IntPtr(exStyle));

            if (TryAttachBehindDesktopIcons(hwnd))
            {
                _attachedToDesktopShell = true;
                return;
            }

            // Path C: safe fallback directly behind the owner Personalization window
            if (_ownerRef != null)
            {
                IntPtr ownerHwnd = new WindowInteropHelper(_ownerRef).Handle;
                if (ownerHwnd != IntPtr.Zero)
                {
                    SetWindowPos(hwnd, ownerHwnd, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
                }
            }
        }
        catch
        {
            // Non-fatal fallback
        }
    }

    private bool TryAttachBehindDesktopIcons(IntPtr hwnd)
    {
        IntPtr progman = FindWindowW("Progman", null);
        if (progman == IntPtr.Zero)
        {
            return false;
        }

        // Request the desktop shell worker hierarchy (Windows 11 24H2/25H2 raised desktop uses 0xD, 0x1).
        SendMessageTimeoutW(progman, WmSpawnWorker, new IntPtr(0xD), new IntPtr(0x1), SmtoNormal, 500, out _);

        int vx = GetSystemMetrics(SmXVirtualScreen);
        int vy = GetSystemMetrics(SmYVirtualScreen);
        int vw = GetSystemMetrics(SmCxVirtualScreen);
        int vh = GetSystemMetrics(SmCyVirtualScreen);
        if (vw <= 0 || vh <= 0)
        {
            return false;
        }

        // Path A: Windows 11 24H2/25H2 — SHELLDLL_DefView is a direct child of Progman.
        IntPtr defView = FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero)
        {
            _shellDefView = defView;
            IntPtr bgWorker = FindWindowExW(progman, IntPtr.Zero, "WorkerW", null);
            if (bgWorker == IntPtr.Zero)
            {
                SendMessageTimeoutW(progman, WmSpawnWorker, IntPtr.Zero, IntPtr.Zero, SmtoNormal, 500, out _);
            }

            if (SetParent(hwnd, progman) == IntPtr.Zero && Marshal.GetLastWin32Error() != 0)
            {
                return false;
            }

            int x = 0;
            int y = 0;
            if (GetWindowRect(progman, out NativeRect pr))
            {
                x = vx - pr.Left;
                y = vy - pr.Top;
            }

            // Place directly AFTER (behind) SHELLDLL_DefView so icons stay crisply above the transition.
            bool ok = SetWindowPos(hwnd, defView, x, y, vw, vh, SwpNoActivate | SwpShowWindow);
            if (!ok)
            {
                SetParent(hwnd, IntPtr.Zero);
                return false;
            }

            RedrawWindow(defView, IntPtr.Zero, IntPtr.Zero, RdwInvalidate | RdwAllChildren | RdwUpdateNow);
            return true;
        }

        // Path B: Pre-24H2 Windows 10/11 — SHELLDLL_DefView lives inside a top-level WorkerW.
        SendMessageTimeoutW(progman, WmSpawnWorker, IntPtr.Zero, IntPtr.Zero, SmtoNormal, 500, out _);
        IntPtr holderWorker = IntPtr.Zero;
        IntPtr foundDefView = IntPtr.Zero;
        EnumWindows((topHwnd, _) =>
        {
            IntPtr child = FindWindowExW(topHwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (child != IntPtr.Zero)
            {
                holderWorker = topHwnd;
                foundDefView = child;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        if (holderWorker == IntPtr.Zero)
        {
            return false;
        }

        IntPtr targetWorker = FindWindowExW(IntPtr.Zero, holderWorker, "WorkerW", null);
        if (targetWorker == IntPtr.Zero)
        {
            return false;
        }

        _shellDefView = foundDefView;
        long style = GetWindowLongPtr64(hwnd, GwlStyle).ToInt64();
        style = (style & ~WsPopup) | WsChild;
        SetWindowLongPtr64(hwnd, GwlStyle, new IntPtr(style));

        if (SetParent(hwnd, targetWorker) == IntPtr.Zero && Marshal.GetLastWin32Error() != 0)
        {
            return false;
        }

        int tx = 0;
        int ty = 0;
        if (GetWindowRect(targetWorker, out NativeRect wr))
        {
            tx = vx - wr.Left;
            ty = vy - wr.Top;
        }

        SetWindowPos(hwnd, IntPtr.Zero, tx, ty, vw, vh, SwpNoActivate | SwpNoZOrder | SwpShowWindow | SwpFrameChanged);
        return true;
    }

    private void DetachFromDesktopShell()
    {
        if (!_attachedToDesktopShell || _detached)
        {
            return;
        }

        _detached = true;
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                SetParent(hwnd, IntPtr.Zero);
            }
            if (_shellDefView != IntPtr.Zero)
            {
                RedrawWindow(_shellDefView, IntPtr.Zero, IntPtr.Zero, RdwInvalidate | RdwAllChildren);
            }
        }
        catch
        {
            // Non-fatal cleanup
        }
    }

    public static void PlayTransition(
        Window? ownerWindow,
        string? oldWallpaperPath,
        string newWallpaperPath,
        AuraWallpaperTransition transition,
        Point normalizedOrigin,
        Action applyRealWallpaperAction,
        Action? onFinished = null)
    {
        if (AuraMotion.ShouldReduceMotion ||
            string.IsNullOrWhiteSpace(newWallpaperPath) ||
            !File.Exists(newWallpaperPath))
        {
            applyRealWallpaperAction();
            onFinished?.Invoke();
            return;
        }

        BitmapImage? oldBmp = TryLoadBitmap(oldWallpaperPath, 1920);
        BitmapImage? newBmp = TryLoadBitmap(newWallpaperPath, 1920);

        if (newBmp == null || oldBmp == null)
        {
            applyRealWallpaperAction();
            onFinished?.Invoke();
            return;
        }

        bool applied = false;
        void EnsureApplied()
        {
            if (applied) return;
            applied = true;
            try { applyRealWallpaperAction(); } catch { }
        }

        try
        {
            var overlay = new DesktopWallpaperTransitionWindow(ownerWindow);
            overlay.Closed += (_, _) => EnsureApplied();
            overlay._reveal.SetImageImmediate(oldBmp);
            overlay.Show();

            overlay._reveal.TransitionTo(
                newBmp,
                transition,
                normalizedOrigin,
                onMidpoint: EnsureApplied,
                onCompleted: () =>
                {
                    EnsureApplied();
                    var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(70));
                    fadeOut.Completed += (_, _) =>
                    {
                        try
                        {
                            overlay.DetachFromDesktopShell();
                            overlay.Close();
                        }
                        catch { }
                        onFinished?.Invoke();
                    };
                    overlay.BeginAnimation(OpacityProperty, fadeOut);
                });
        }
        catch
        {
            EnsureApplied();
            onFinished?.Invoke();
        }
    }

    private static BitmapImage? TryLoadBitmap(string? path, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path!, UriKind.Absolute);
            bmp.DecodePixelWidth = decodeWidth;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
