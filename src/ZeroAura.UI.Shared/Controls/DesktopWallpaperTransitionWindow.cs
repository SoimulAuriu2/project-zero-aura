using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using ZeroAura.Core.Models;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// Pure-Win32 WS_EX_LAYERED GDI child window placed directly behind desktop icons (SHELLDLL_DefView)
/// and above WorkerW inside Progman on Windows 11 24H2/25H2/26300 (WS_EX_NOREDIRECTIONBITMAP).
/// Because WS_EX_LAYERED is set AT WINDOW CREATION TIME via CreateWindowExW and content is rendered
/// via 32-bit DIBSections + BitBlt/regions/AlphaBlend, it composites reliably at 60 FPS directly
/// beneath desktop icons, widgets, and app windows with zero white flash or focus steal.
/// </summary>
public sealed class DesktopWallpaperTransitionWindow
{
    private const string WindowClassName = "ZeroAuraDesktopTransitionCls";

    private const uint WsChild = 0x40000000;
    private const uint WsPopup = 0x80000000;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExNoActivate = 0x08000000;
    private const uint LwaAlpha = 0x02;

    private const uint WmDestroy = 0x0002;
    private const uint WmPaint = 0x000F;
    private const uint WmEraseBkgnd = 0x0014;
    private const uint WmSpawnWorker = 0x052C;
    private const uint SmtoNormal = 0x0000;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;

    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private const uint RdwInvalidate = 0x0001;
    private const uint RdwAllChildren = 0x0080;
    private const uint RdwUpdateNow = 0x0100;

    private const uint SrcCopy = 0x00CC0020;
    private const uint DibRgbColors = 0;
    private const byte AcSrcOver = 0x00;

    private static readonly IntPtr HwndBottom = new(1);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
        public NativePoint(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public IntPtr hdc;
        public int fErase;
        public NativeRect rcPaint;
        public int fRestore;
        public int fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader bmiHeader;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hWnd, out PaintStruct lpPaint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EndPaint(IntPtr hWnd, ref PaintStruct lpPaint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, [MarshalAs(UnmanagedType.Bool)] bool bErase);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint crKey, byte bAlpha, uint dwFlags);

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

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc, ref BitmapInfo pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(
        IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, uint rop);

    [DllImport("gdi32.dll")]
    private static extern int SelectClipRgn(IntPtr hdc, IntPtr hrgn);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateEllipticRgn(int x1, int y1, int x2, int y2);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int cx, int cy);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreatePolygonRgn(NativePoint[] pptl, int cPoint, int iMode);

    [DllImport("msimg32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AlphaBlend(
        IntPtr hdcDest, int xoriginDest, int yoriginDest, int wDest, int hDest,
        IntPtr hdcSrc, int xoriginSrc, int yoriginSrc, int wSrc, int hSrc, BlendFunction ftn);

    private static readonly WndProcDelegate SharedWndProc = StaticWndProc;
    private static readonly Dictionary<IntPtr, DesktopWallpaperTransitionWindow> ActiveInstances = new();
    private static ushort _classAtom;
    private static DesktopWallpaperTransitionWindow? _current;

    private readonly int _width;
    private readonly int _height;
    private readonly AuraWallpaperTransition _transition;
    private readonly Point _origin;
    private readonly Dispatcher _dispatcher;

    private IntPtr _hwnd;
    private IntPtr _shellDefView;
    private IntPtr _oldDc, _oldDib, _oldPrev;
    private IntPtr _newDc, _newDib, _newPrev;
    private IntPtr _backDc, _backDib, _backPrev;
    private AuraSpringAnimator? _spring;
    private DispatcherTimer? _holdTimer;
    private DispatcherTimer? _safetyTimer;
    private bool _disposed;

    private DesktopWallpaperTransitionWindow(
        Dispatcher dispatcher,
        int width,
        int height,
        AuraWallpaperTransition transition,
        Point origin)
    {
        _dispatcher = dispatcher;
        _width = width;
        _height = height;
        _transition = transition;
        _origin = origin;
    }

    private static IntPtr StaticWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmEraseBkgnd)
        {
            return new IntPtr(1);
        }

        if (msg == WmPaint)
        {
            if (ActiveInstances.TryGetValue(hWnd, out var inst) && !inst._disposed && inst._backDc != IntPtr.Zero)
            {
                IntPtr hdc = BeginPaint(hWnd, out PaintStruct ps);
                if (hdc != IntPtr.Zero)
                {
                    BitBlt(hdc, 0, 0, inst._width, inst._height, inst._backDc, 0, 0, SrcCopy);
                }
                EndPaint(hWnd, ref ps);
                return IntPtr.Zero;
            }
        }
        else if (msg == WmDestroy)
        {
            ActiveInstances.Remove(hWnd);
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private static bool EnsureWindowClassRegistered()
    {
        if (_classAtom != 0) return true;
        var wc = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            style = 0,
            lpfnWndProc = SharedWndProc,
            hInstance = GetModuleHandleW(null),
            hbrBackground = IntPtr.Zero,
            lpszClassName = WindowClassName
        };
        _classAtom = RegisterClassExW(ref wc);
        return _classAtom != 0;
    }

    /// <summary>
    /// Reads the live active Windows wallpaper path straight from HKCU\Control Panel\Desktop\WallPaper,
    /// falling back to TranscodedWallpaper and finally the provided cached path.
    /// </summary>
    public static string? ResolveLiveWallpaperPath(string? fallbackPath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: false);
            if (key?.GetValue("WallPaper") is string regPath &&
                !string.IsNullOrWhiteSpace(regPath) &&
                File.Exists(regPath))
            {
                return regPath;
            }
        }
        catch { }

        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string transcoded = Path.Combine(appData, "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
            if (File.Exists(transcoded))
            {
                return transcoded;
            }
        }
        catch { }

        return !string.IsNullOrWhiteSpace(fallbackPath) && File.Exists(fallbackPath) ? fallbackPath : null;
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

        Dispatcher disp = ownerWindow?.Dispatcher ?? Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        int vx = GetSystemMetrics(SmXVirtualScreen);
        int vy = GetSystemMetrics(SmYVirtualScreen);
        int vw = GetSystemMetrics(SmCxVirtualScreen);
        int vh = GetSystemMetrics(SmCyVirtualScreen);
        if (vw <= 0 || vh <= 0)
        {
            applyRealWallpaperAction();
            onFinished?.Invoke();
            return;
        }

        BitmapImage? oldBmp = TryLoadBitmap(oldWallpaperPath, Math.Min(vw, 1920));
        BitmapImage? newBmp = TryLoadBitmap(newWallpaperPath, Math.Min(vw, 1920));
        if (oldBmp == null || newBmp == null)
        {
            applyRealWallpaperAction();
            onFinished?.Invoke();
            return;
        }

        // Cancel any previous in-flight desktop transition cleanly.
        try { _current?.Dispose(applyPending: applyRealWallpaperAction); } catch { }

        var inst = new DesktopWallpaperTransitionWindow(disp, vw, vh, transition, normalizedOrigin);
        _current = inst;

        bool applied = false;
        void EnsureApplied()
        {
            if (applied) return;
            applied = true;
            try { applyRealWallpaperAction(); } catch { }
        }

        try
        {
            if (!EnsureWindowClassRegistered() ||
                !inst.CreateScaledDib(oldBmp, out inst._oldDc, out inst._oldDib, out inst._oldPrev) ||
                !inst.CreateScaledDib(newBmp, out inst._newDc, out inst._newDib, out inst._newPrev) ||
                !inst.CreateEmptyDib(out inst._backDc, out inst._backDib, out inst._backPrev))
            {
                inst.Dispose(null);
                EnsureApplied();
                onFinished?.Invoke();
                return;
            }

            // Seed back buffer with old wallpaper before showing so frame 0 has zero flicker.
            BitBlt(inst._backDc, 0, 0, vw, vh, inst._oldDc, 0, 0, SrcCopy);
            oldBmp = null;
            newBmp = null;

            if (!inst.CreateAndAttachHostWindow(vx, vy, vw, vh))
            {
                inst.Dispose(null);
                EnsureApplied();
                onFinished?.Invoke();
                return;
            }

            inst._safetyTimer = new DispatcherTimer(DispatcherPriority.Background, disp)
            {
                Interval = TimeSpan.FromMilliseconds(3200)
            };
            inst._safetyTimer.Tick += (_, _) =>
            {
                EnsureApplied();
                inst.Dispose(null);
                onFinished?.Invoke();
            };
            inst._safetyTimer.Start();

            inst._spring = new AuraSpringAnimator(0.0, t =>
            {
                if (inst._disposed) return;
                double clamped = Math.Max(0.0, Math.Min(1.0, t));
                inst.RenderFrame(clamped);

                // Apply real Windows wallpaper only AFTER the 60 FPS spring finishes so Explorer's
                // WM_SETTINGCHANGE broadcast never hitches or stalls the transition mid-flight.
                if (clamped >= 0.996)
                {
                    inst.RenderFrame(1.0);
                    EnsureApplied();
                    inst._spring?.Stop();
                    inst._holdTimer = new DispatcherTimer(DispatcherPriority.Background, disp)
                    {
                        Interval = TimeSpan.FromMilliseconds(420)
                    };
                    inst._holdTimer.Tick += (_, _) =>
                    {
                        inst._holdTimer?.Stop();
                        inst.Dispose(null);
                        onFinished?.Invoke();
                    };
                    inst._holdTimer.Start();
                }
            }, dampingRatio: 1.0, response: 0.58, epsilon: 0.002);

            inst._spring.SetTarget(1.0);
        }
        catch
        {
            inst.Dispose(null);
            EnsureApplied();
            onFinished?.Invoke();
        }
    }

    private bool CreateAndAttachHostWindow(int vx, int vy, int vw, int vh)
    {
        IntPtr hInst = GetModuleHandleW(null);
        uint exStyle = WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate;

        IntPtr progman = FindWindowW("Progman", null);
        if (progman != IntPtr.Zero)
        {
            SendMessageTimeoutW(progman, WmSpawnWorker, new IntPtr(0xD), new IntPtr(0x1), SmtoNormal, 500, out _);

            // Path A: Windows 11 24H2/25H2/26300 Raised Desktop (SHELLDLL_DefView is direct child of Progman).
            IntPtr defView = FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                _shellDefView = defView;
                IntPtr bgWorker = FindWindowExW(progman, IntPtr.Zero, "WorkerW", null);
                int x = 0, y = 0;
                if (GetWindowRect(progman, out NativeRect pr))
                {
                    x = vx - pr.Left;
                    y = vy - pr.Top;
                }

                // WS_EX_LAYERED MUST be passed at CreateWindowExW time on Windows 11 26300.
                _hwnd = CreateWindowExW(exStyle, WindowClassName, string.Empty, WsChild, x, y, vw, vh, progman, IntPtr.Zero, hInst, IntPtr.Zero);
                if (_hwnd != IntPtr.Zero)
                {
                    ActiveInstances[_hwnd] = this;
                    SetLayeredWindowAttributes(_hwnd, 0, 255, LwaAlpha);
                    SetWindowPos(_hwnd, defView, x, y, vw, vh, SwpNoActivate | SwpShowWindow | SwpFrameChanged);
                    if (bgWorker != IntPtr.Zero)
                    {
                        SetWindowPos(bgWorker, _hwnd, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
                    }
                    RedrawWindow(defView, IntPtr.Zero, IntPtr.Zero, RdwInvalidate | RdwAllChildren | RdwUpdateNow);
                    UpdateWindow(_hwnd);
                    return true;
                }
            }

            // Path B: Pre-24H2 Windows 10/11 sibling WorkerW behind SHELLDLL_DefView.
            SendMessageTimeoutW(progman, WmSpawnWorker, IntPtr.Zero, IntPtr.Zero, SmtoNormal, 500, out _);
            IntPtr holderWorker = IntPtr.Zero;
            IntPtr foundDef = IntPtr.Zero;
            EnumWindows((top, _) =>
            {
                IntPtr child = FindWindowExW(top, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (child != IntPtr.Zero)
                {
                    holderWorker = top;
                    foundDef = child;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (holderWorker != IntPtr.Zero)
            {
                IntPtr targetWorker = FindWindowExW(IntPtr.Zero, holderWorker, "WorkerW", null);
                if (targetWorker != IntPtr.Zero)
                {
                    _shellDefView = foundDef;
                    int tx = 0, ty = 0;
                    if (GetWindowRect(targetWorker, out NativeRect wr))
                    {
                        tx = vx - wr.Left;
                        ty = vy - wr.Top;
                    }
                    _hwnd = CreateWindowExW(exStyle, WindowClassName, string.Empty, WsChild, tx, ty, vw, vh, targetWorker, IntPtr.Zero, hInst, IntPtr.Zero);
                    if (_hwnd != IntPtr.Zero)
                    {
                        ActiveInstances[_hwnd] = this;
                        SetLayeredWindowAttributes(_hwnd, 0, 255, LwaAlpha);
                        SetWindowPos(_hwnd, IntPtr.Zero, tx, ty, vw, vh, SwpNoZOrder | SwpNoActivate | SwpShowWindow | SwpFrameChanged);
                        UpdateWindow(_hwnd);
                        return true;
                    }
                }
            }
        }

        // Path C fallback: bottom-most top-level layered popup window.
        _hwnd = CreateWindowExW(exStyle, WindowClassName, string.Empty, WsPopup, vx, vy, vw, vh, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) return false;
        ActiveInstances[_hwnd] = this;
        SetLayeredWindowAttributes(_hwnd, 0, 255, LwaAlpha);
        SetWindowPos(_hwnd, HwndBottom, vx, vy, vw, vh, SwpNoActivate | SwpShowWindow);
        UpdateWindow(_hwnd);
        return true;
    }

    private void RenderFrame(double t)
    {
        if (_disposed || _hwnd == IntPtr.Zero || _backDc == IntPtr.Zero) return;
        int w = _width;
        int h = _height;

        if (t >= 0.999)
        {
            BitBlt(_backDc, 0, 0, w, h, _newDc, 0, 0, SrcCopy);
        }
        else
        {
            switch (_transition)
            {
                case AuraWallpaperTransition.Wipe:
                {
                    BitBlt(_backDc, 0, 0, w, h, _oldDc, 0, 0, SrcCopy);
                    int cw = Math.Max(0, Math.Min(w, (int)Math.Round(w * t)));
                    if (cw > 0) BitBlt(_backDc, 0, 0, cw, h, _newDc, 0, 0, SrcCopy);
                    break;
                }
                case AuraWallpaperTransition.Wave:
                {
                    BitBlt(_backDc, 0, 0, w, h, _oldDc, 0, 0, SrcCopy);
                    int slant = (int)Math.Round(w * 0.16);
                    int leadX = (int)Math.Round((w + slant) * t);
                    var pts = new[]
                    {
                        new NativePoint(-slant, 0),
                        new NativePoint(leadX, 0),
                        new NativePoint(leadX - slant, h),
                        new NativePoint(-slant, h)
                    };
                    IntPtr rgn = CreatePolygonRgn(pts, 4, 1);
                    if (rgn != IntPtr.Zero)
                    {
                        SelectClipRgn(_backDc, rgn);
                        BitBlt(_backDc, 0, 0, w, h, _newDc, 0, 0, SrcCopy);
                        SelectClipRgn(_backDc, IntPtr.Zero);
                        DeleteObject(rgn);
                    }
                    break;
                }
                case AuraWallpaperTransition.Center:
                {
                    BitBlt(_backDc, 0, 0, w, h, _oldDc, 0, 0, SrcCopy);
                    int rw = (int)Math.Round(w * t * 0.52);
                    int rh = (int)Math.Round(h * t * 0.52);
                    int cx = w / 2;
                    int cy = h / 2;
                    int corner = (int)Math.Round((1.0 - t) * Math.Min(w, h) * 0.25);
                    IntPtr rgn = CreateRoundRectRgn(cx - rw, cy - rh, cx + rw, cy + rh, corner, corner);
                    if (rgn != IntPtr.Zero)
                    {
                        SelectClipRgn(_backDc, rgn);
                        BitBlt(_backDc, 0, 0, w, h, _newDc, 0, 0, SrcCopy);
                        SelectClipRgn(_backDc, IntPtr.Zero);
                        DeleteObject(rgn);
                    }
                    break;
                }
                case AuraWallpaperTransition.Outer:
                {
                    BitBlt(_backDc, 0, 0, w, h, _newDc, 0, 0, SrcCopy);
                    int cx = w / 2;
                    int cy = h / 2;
                    double maxR = Math.Sqrt(cx * (double)cx + cy * (double)cy) + 8.0;
                    int r = Math.Max(0, (int)Math.Round(maxR * (1.0 - t)));
                    if (r > 0)
                    {
                        IntPtr rgn = CreateEllipticRgn(cx - r, cy - r, cx + r, cy + r);
                        if (rgn != IntPtr.Zero)
                        {
                            SelectClipRgn(_backDc, rgn);
                            BitBlt(_backDc, 0, 0, w, h, _oldDc, 0, 0, SrcCopy);
                            SelectClipRgn(_backDc, IntPtr.Zero);
                            DeleteObject(rgn);
                        }
                    }
                    break;
                }
                case AuraWallpaperTransition.Fade:
                {
                    BitBlt(_backDc, 0, 0, w, h, _oldDc, 0, 0, SrcCopy);
                    var bf = new BlendFunction
                    {
                        BlendOp = AcSrcOver,
                        BlendFlags = 0,
                        SourceConstantAlpha = (byte)Math.Max(0, Math.Min(255, Math.Round(t * 255.0))),
                        AlphaFormat = 0
                    };
                    AlphaBlend(_backDc, 0, 0, w, h, _newDc, 0, 0, w, h, bf);
                    break;
                }
                default: // Grow circular Hyprland reveal from normalizedOrigin
                {
                    BitBlt(_backDc, 0, 0, w, h, _oldDc, 0, 0, SrcCopy);
                    int ox = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, _origin.X)) * w);
                    int oy = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, _origin.Y)) * h);
                    double dx = Math.Max(ox, w - ox);
                    double dy = Math.Max(oy, h - oy);
                    double maxR = Math.Sqrt(dx * dx + dy * dy) + 8.0;
                    int r = Math.Max(1, (int)Math.Round(maxR * t));
                    IntPtr rgn = CreateEllipticRgn(ox - r, oy - r, ox + r, oy + r);
                    if (rgn != IntPtr.Zero)
                    {
                        SelectClipRgn(_backDc, rgn);
                        BitBlt(_backDc, 0, 0, w, h, _newDc, 0, 0, SrcCopy);
                        SelectClipRgn(_backDc, IntPtr.Zero);
                        DeleteObject(rgn);
                    }
                    break;
                }
            }
        }

        InvalidateRect(_hwnd, IntPtr.Zero, false);
        UpdateWindow(_hwnd);
    }

    private bool CreateScaledDib(BitmapImage src, out IntPtr memDc, out IntPtr hDib, out IntPtr prevObj)
    {
        memDc = IntPtr.Zero;
        hDib = IntPtr.Zero;
        prevObj = IntPtr.Zero;
        try
        {
            double scaleX = _width / (double)src.PixelWidth;
            double scaleY = _height / (double)src.PixelHeight;
            double scale = Math.Max(scaleX, scaleY);
            double drawW = src.PixelWidth * scale;
            double drawH = src.PixelHeight * scale;
            double drawX = (_width - drawW) * 0.5;
            double drawY = (_height - drawH) * 0.5;

            var dv = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.Linear);
            using (var dc = dv.RenderOpen())
            {
                dc.DrawImage(src, new Rect(drawX, drawY, drawW, drawH));
            }
            var rtb = new RenderTargetBitmap(_width, _height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);

            if (!CreateEmptyDibInternal(out memDc, out hDib, out prevObj, out IntPtr bitsPtr))
            {
                return false;
            }

            int stride = _width * 4;
            rtb.CopyPixels(new Int32Rect(0, 0, _width, _height), bitsPtr, stride * _height, stride);
            return true;
        }
        catch
        {
            FreeDib(ref memDc, ref hDib, ref prevObj);
            return false;
        }
    }

    private bool CreateEmptyDib(out IntPtr memDc, out IntPtr hDib, out IntPtr prevObj)
    {
        return CreateEmptyDibInternal(out memDc, out hDib, out prevObj, out _);
    }

    private bool CreateEmptyDibInternal(out IntPtr memDc, out IntPtr hDib, out IntPtr prevObj, out IntPtr bitsPtr)
    {
        memDc = IntPtr.Zero;
        hDib = IntPtr.Zero;
        prevObj = IntPtr.Zero;
        bitsPtr = IntPtr.Zero;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return false;
        try
        {
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return false;

            var bmi = new BitmapInfo
            {
                bmiHeader = new BitmapInfoHeader
                {
                    biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                    biWidth = _width,
                    biHeight = -_height, // top-down DIB matches WPF Pbgra32 row order
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0 // BI_RGB
                }
            };

            hDib = CreateDIBSection(memDc, ref bmi, DibRgbColors, out bitsPtr, IntPtr.Zero, 0);
            if (hDib == IntPtr.Zero || bitsPtr == IntPtr.Zero)
            {
                DeleteDC(memDc);
                memDc = IntPtr.Zero;
                return false;
            }

            prevObj = SelectObject(memDc, hDib);
            return true;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static void FreeDib(ref IntPtr memDc, ref IntPtr hDib, ref IntPtr prevObj)
    {
        if (memDc != IntPtr.Zero && prevObj != IntPtr.Zero) SelectObject(memDc, prevObj);
        if (hDib != IntPtr.Zero) DeleteObject(hDib);
        if (memDc != IntPtr.Zero) DeleteDC(memDc);
        prevObj = IntPtr.Zero;
        hDib = IntPtr.Zero;
        memDc = IntPtr.Zero;
    }

    private void Dispose(Action? applyPending)
    {
        if (_disposed) return;
        _disposed = true;
        if (ReferenceEquals(_current, this)) _current = null;

        try { applyPending?.Invoke(); } catch { }
        try { _spring?.Dispose(); } catch { }
        try { _holdTimer?.Stop(); } catch { }
        try { _safetyTimer?.Stop(); } catch { }

        if (_hwnd != IntPtr.Zero)
        {
            ActiveInstances.Remove(_hwnd);
            try { DestroyWindow(_hwnd); } catch { }
            _hwnd = IntPtr.Zero;
        }
        if (_shellDefView != IntPtr.Zero)
        {
            try { RedrawWindow(_shellDefView, IntPtr.Zero, IntPtr.Zero, RdwInvalidate | RdwAllChildren); } catch { }
            _shellDefView = IntPtr.Zero;
        }

        FreeDib(ref _oldDc, ref _oldDib, ref _oldPrev);
        FreeDib(ref _newDc, ref _newDib, ref _newPrev);
        FreeDib(ref _backDc, ref _backDib, ref _backPrev);
    }

    private static BitmapImage? TryLoadBitmap(string? path, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(path!);
            if (bytes.Length == 0) return null;

            using var ms = new MemoryStream(bytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = ms;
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
