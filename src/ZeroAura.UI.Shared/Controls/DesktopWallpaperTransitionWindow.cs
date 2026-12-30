using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using ZeroAura.Core.Models;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// Win32 layered child window placed between the desktop icons (SHELLDLL_DefView) and the wallpaper (WorkerW).
/// It shows the old wallpaper, the real one is applied underneath straight away, and the reveal plays on its own
/// render thread so neither the app nor Explorer can stall it. Layered child windows need the supportedOS entry
/// in the host exe's app.manifest; without it CreateWindowExW fails and the wallpaper is applied unanimated.
/// </summary>
public sealed class DesktopWallpaperTransitionWindow
{
    private const string WindowClassName = "ZeroAuraDesktopTransitionCls";

    private const uint WsChild = 0x40000000;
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
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;

    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    private const uint SrcCopy = 0x00CC0020;
    private const uint DibRgbColors = 0;
    private const uint GwHwndPrev = 3;
    private const uint PmRemove = 0x0001;

    private const int BlockSize = 32;
    private const double DurationMs = 1200.0;
    private const double FadeOutMs = 200.0;
    private const double ExplorerSettleMs = 700.0;
    private const double MaxHoldMs = 15000.0;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref NativeRect rect, IntPtr lParam);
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
    private struct NativeMsg
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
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

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessageW(out NativeMsg msg, IntPtr hWnd, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref NativeMsg msg);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    private static readonly WndProcDelegate SharedWndProc = StaticWndProc;
    private static readonly ConcurrentDictionary<IntPtr, DesktopWallpaperTransitionWindow> ActiveInstances = new();
    private static ushort _classAtom;
    private static DesktopWallpaperTransitionWindow? _current;
    private static Task _applyChain = Task.CompletedTask;

    private readonly int _left, _top, _width, _height;
    private readonly AuraWallpaperTransition _transition;
    private readonly Point _origin;
    private readonly object _gate = new();
    private readonly ManualResetEventSlim _frozen = new(false);
    private readonly ManualResetEventSlim _released = new(false);
    private volatile bool _handoff;
    private bool _closed;

    private IntPtr _hwnd;
    private IntPtr _progman;
    private IntPtr _shellDefView;
    private IntPtr _backDc, _backDib, _backPrev, _backBits;
    private int[] _old = Array.Empty<int>();
    private int[] _new = Array.Empty<int>();
    private bool[] _finishedBlocks = Array.Empty<bool>();

    private DesktopWallpaperTransitionWindow(
        int left, int top, int width, int height, AuraWallpaperTransition transition, Point origin)
    {
        _left = left;
        _top = top;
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
            if (ActiveInstances.TryGetValue(hWnd, out var inst) && inst._backDc != IntPtr.Zero)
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
            ActiveInstances.TryRemove(hWnd, out _);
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
    public static TimeSpan RevealTime => TimeSpan.FromMilliseconds(DurationMs);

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

    /// <summary>
    /// Must be called on the UI thread. <paramref name="applyRealWallpaper"/> runs exactly once on that thread and
    /// its task must complete when Windows has been given the new wallpaper.
    /// </summary>
    public static void PlayTransition(
        Window? ownerWindow,
        string? oldWallpaperPath,
        string newWallpaperPath,
        AuraWallpaperTransition transition,
        Point normalizedOrigin,
        Func<Task> applyRealWallpaper)
    {
        int vw = GetSystemMetrics(SmCxVirtualScreen);
        int vh = GetSystemMetrics(SmCyVirtualScreen);
        if (AuraMotion.ShouldReduceMotion || vw <= 0 || vh <= 0 ||
            !File.Exists(newWallpaperPath) || !EnsureWindowClassRegistered())
        {
            _ = ApplyInOrderAsync(applyRealWallpaper);
            return;
        }

        Dispatcher ui = ownerWindow?.Dispatcher ?? Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        var previous = _current;
        var inst = new DesktopWallpaperTransitionWindow(
            GetSystemMetrics(SmXVirtualScreen), GetSystemMetrics(SmYVirtualScreen), vw, vh, transition, normalizedOrigin);
        _current = inst;

        var thread = new Thread(() => inst.Run(
            previous, oldWallpaperPath, newWallpaperPath,
            () => ui.InvokeAsync(() => ApplyInOrderAsync(applyRealWallpaper)).Task.Unwrap()))
        {
            IsBackground = true,
            Name = "ZeroAura wallpaper transition",
            Priority = ThreadPriority.AboveNormal
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Queues applies so that when wallpapers are switched rapidly the last one picked wins.</summary>
    private static Task ApplyInOrderAsync(Func<Task> apply)
    {
        return _applyChain = Next(_applyChain);

        async Task Next(Task previous)
        {
            await previous;
            try { await apply(); } catch { }
        }
    }

    private void Run(DesktopWallpaperTransitionWindow? previous, string? oldPath, string newPath, Func<Task> apply)
    {
        Task? applying = null;
        try
        {
            List<Int32Rect> monitors = GetMonitors();
            int[]? next = LoadPixels(newPath, monitors);
            // Start from what is on screen right now, so switching mid-reveal never jumps.
            int[]? start = next == null ? null : previous?.FreezeAndSnapshot() ?? LoadPixels(oldPath, monitors);
            if (next != null && start != null && start.Length == next.Length && CreateBackBuffer())
            {
                _old = start;
                _new = next;
                _finishedBlocks = new bool[((_width + BlockSize - 1) / BlockSize) * ((_height + BlockSize - 1) / BlockSize)];
                Marshal.Copy(_old, 0, _backBits, _old.Length);
                if (CreateHostWindow())
                {
                    DwmFlush();
                    previous?._released.Set();
                    applying = apply();
                    Animate(applying);
                }
            }
        }
        catch { }
        finally
        {
            try { applying ??= apply(); } catch { }
            previous?._released.Set();
            Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private void Animate(Task applying)
    {
        // Same curve as swww/awww, the wallpaper daemon most Hyprland setups use.
        var ease = new KeySpline(0.54, 0.0, 0.34, 0.99);
        var clock = Stopwatch.StartNew();
        double t = 0.0;
        while (t < 1.0)
        {
            if (!Pump()) return;
            t = Math.Min(1.0, clock.Elapsed.TotalMilliseconds / DurationMs);
            RenderFrame(t >= 1.0 ? 1.0 : ease.GetSplineProgress(t));
            DwmFlush();
        }

        // Stay on top of the real wallpaper until Explorer has loaded it and finished its own cross-fade.
        clock.Restart();
        double appliedAt = -1.0;
        while (clock.Elapsed.TotalMilliseconds < MaxHoldMs)
        {
            if (!Pump()) return;
            if (appliedAt < 0 && applying.IsCompleted) appliedAt = clock.Elapsed.TotalMilliseconds;
            if (appliedAt >= 0 && clock.Elapsed.TotalMilliseconds - appliedAt > ExplorerSettleMs && !IsExplorerFading()) break;
            Thread.Sleep(10);
        }

        clock.Restart();
        double fade = 0.0;
        while (fade < 1.0)
        {
            if (!Pump()) return;
            fade = Math.Min(1.0, clock.Elapsed.TotalMilliseconds / FadeOutMs);
            SetLayeredWindowAttributes(_hwnd, 0, (byte)Math.Round(255.0 * (1.0 - fade)), LwaAlpha);
            DwmFlush();
        }
    }

    /// <summary>Handles window messages and keeps the z-order. False when a newer transition or an Explorer restart ends this one.</summary>
    private bool Pump()
    {
        while (PeekMessageW(out NativeMsg msg, IntPtr.Zero, 0, 0, PmRemove)) DispatchMessageW(ref msg);
        if (_handoff || !IsWindow(_hwnd)) return false;

        // Explorer inserts its cross-fade WorkerW directly under the icons, on top of this window.
        if (_shellDefView != IntPtr.Zero && GetWindow(_hwnd, GwHwndPrev) != _shellDefView)
        {
            SetWindowPos(_hwnd, _shellDefView, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
        return true;
    }

    private bool IsExplorerFading()
    {
        if (_shellDefView == IntPtr.Zero) return false;
        IntPtr first = FindWindowExW(_progman, IntPtr.Zero, "WorkerW", null);
        return first != IntPtr.Zero && FindWindowExW(_progman, first, "WorkerW", null) != IntPtr.Zero;
    }

    private int[]? FreezeAndSnapshot()
    {
        lock (_gate)
        {
            if (_closed) return null;
            _handoff = true;
        }
        _frozen.Wait();
        if (_backBits == IntPtr.Zero) return null;
        var pixels = new int[_width * _height];
        Marshal.Copy(_backBits, pixels, 0, pixels.Length);
        return pixels;
    }

    private void Close()
    {
        bool handoff;
        lock (_gate)
        {
            _closed = true;
            handoff = _handoff;
        }
        _frozen.Set();
        if (handoff) _released.Wait(); // the next transition is copying this frame and covering this window

        if (_hwnd != IntPtr.Zero)
        {
            ActiveInstances.TryRemove(_hwnd, out _);
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
        if (_backDc != IntPtr.Zero && _backPrev != IntPtr.Zero) SelectObject(_backDc, _backPrev);
        if (_backDib != IntPtr.Zero) DeleteObject(_backDib);
        if (_backDc != IntPtr.Zero) DeleteDC(_backDc);
        _backDc = _backDib = _backPrev = _backBits = IntPtr.Zero;
        _old = _new = Array.Empty<int>();
    }

    private bool CreateHostWindow()
    {
        _progman = FindWindowW("Progman", null);
        if (_progman == IntPtr.Zero) return false;
        SendMessageTimeoutW(_progman, WmSpawnWorker, new IntPtr(0xD), new IntPtr(0x1), SmtoNormal, 500, out _);

        // Windows 11 24H2+: icons and wallpaper are siblings inside Progman.
        IntPtr parent = _progman;
        _shellDefView = FindWindowExW(_progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (_shellDefView == IntPtr.Zero)
        {
            // Older Windows: the wallpaper WorkerW is the top-level window right behind the one holding the icons.
            SendMessageTimeoutW(_progman, WmSpawnWorker, IntPtr.Zero, IntPtr.Zero, SmtoNormal, 500, out _);
            IntPtr iconHost = IntPtr.Zero;
            EnumWindows((top, _) =>
            {
                if (FindWindowExW(top, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) return true;
                iconHost = top;
                return false;
            }, IntPtr.Zero);
            parent = iconHost == IntPtr.Zero ? IntPtr.Zero : FindWindowExW(IntPtr.Zero, iconHost, "WorkerW", null);
            if (parent == IntPtr.Zero) return false; // never cover the icons: apply without animation instead
        }

        GetWindowRect(parent, out NativeRect pr);
        int x = _left - pr.Left;
        int y = _top - pr.Top;
        _hwnd = CreateWindowExW(
            WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate, WindowClassName, string.Empty, WsChild,
            x, y, _width, _height, parent, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) return false;

        ActiveInstances[_hwnd] = this;
        SetLayeredWindowAttributes(_hwnd, 0, 255, LwaAlpha);
        SetWindowPos(_hwnd, _shellDefView, x, y, _width, _height, SwpNoActivate | SwpShowWindow);
        InvalidateRect(_hwnd, IntPtr.Zero, false);
        UpdateWindow(_hwnd);
        return true;
    }

    private void RenderFrame(double t)
    {
        int columns = (_width + BlockSize - 1) / BlockSize;
        int rows = _finishedBlocks.Length / columns;
        double feather = Feather(_height);
        // Edge distance changes by at most ~1.35 per pixel (Wave), so this covers centre-to-corner of a block.
        const double margin = BlockSize * 0.7072 * 1.4;

        Parallel.For(0, rows, row =>
        {
            var line = new int[BlockSize];
            int top = row * BlockSize;
            int bottom = Math.Min(_height, top + BlockSize);
            for (int column = 0; column < columns; column++)
            {
                int block = row * columns + column;
                if (_finishedBlocks[block]) continue;

                int left = column * BlockSize;
                int count = Math.Min(BlockSize, _width - left);
                bool solid = t >= 1.0;
                if (!solid && _transition != AuraWallpaperTransition.Fade)
                {
                    double d = EdgeDistance(_transition, t, left + BlockSize / 2, top + BlockSize / 2, _width, _height, _origin);
                    if (d <= -margin) continue;
                    solid = d >= feather + margin;
                }

                for (int y = top; y < bottom; y++)
                {
                    int offset = y * _width + left;
                    IntPtr target = IntPtr.Add(_backBits, offset * 4);
                    if (solid)
                    {
                        Marshal.Copy(_new, offset, target, count);
                        continue;
                    }
                    for (int i = 0; i < count; i++)
                    {
                        double c = Coverage(_transition, t, left + i, y, _width, _height, _origin);
                        line[i] = Blend(_old[offset + i], _new[offset + i], (uint)(c * 256.0));
                    }
                    Marshal.Copy(line, 0, target, count);
                }
                _finishedBlocks[block] = solid;
            }
        });

        InvalidateRect(_hwnd, IntPtr.Zero, false);
        UpdateWindow(_hwnd);
    }

    private static double Feather(int height) => height * 0.03;

    /// <summary>How much of the new wallpaper shows at a pixel: 0 everywhere at t = 0, 1 everywhere at t = 1.</summary>
    public static double Coverage(AuraWallpaperTransition transition, double t, int x, int y, int width, int height, Point origin)
    {
        if (transition == AuraWallpaperTransition.Fade) return t;
        double c = EdgeDistance(transition, t, x, y, width, height, origin) / Feather(height);
        return c <= 0.0 ? 0.0 : c >= 1.0 ? 1.0 : c;
    }

    /// <summary>Pixels between (x, y) and the reveal edge, positive on the new-wallpaper side.</summary>
    private static double EdgeDistance(AuraWallpaperTransition transition, double t, int x, int y, int width, int height, Point origin)
    {
        double feather = Feather(height);
        double cx = width * 0.5;
        double cy = height * 0.5;
        switch (transition)
        {
            case AuraWallpaperTransition.Wipe:
                return (width + feather) * t - x;
            case AuraWallpaperTransition.Wave:
            {
                double slant = width * 0.16;
                double amplitude = height * 0.03;
                double ripple = amplitude * Math.Sin(2.0 * Math.PI * (3.0 * y / height + t));
                return (width + slant + 2.0 * amplitude + feather) * t - amplitude - x - slant * y / height - ripple;
            }
            case AuraWallpaperTransition.Center:
            {
                double halfW = (cx + feather) * t;
                double halfH = (cy + feather) * t;
                double corner = Math.Min(Math.Min(width, height) * 0.25 * (1.0 - t), Math.Min(halfW, halfH));
                double qx = Math.Abs(x - cx) - halfW + corner;
                double qy = Math.Abs(y - cy) - halfH + corner;
                double ax = Math.Max(qx, 0.0);
                double ay = Math.Max(qy, 0.0);
                return corner - Math.Sqrt(ax * ax + ay * ay) - Math.Min(Math.Max(qx, qy), 0.0);
            }
            case AuraWallpaperTransition.Outer:
            {
                double reach = Math.Sqrt(cx * cx + cy * cy);
                return Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - reach + (reach + feather) * t;
            }
            default:
            {
                double ox = Math.Max(0.0, Math.Min(1.0, origin.X)) * width;
                double oy = Math.Max(0.0, Math.Min(1.0, origin.Y)) * height;
                double dx = Math.Max(ox, width - ox);
                double dy = Math.Max(oy, height - oy);
                return (Math.Sqrt(dx * dx + dy * dy) + feather) * t - Math.Sqrt((x - ox) * (x - ox) + (y - oy) * (y - oy));
            }
        }
    }

    private static int Blend(int from, int to, uint alpha)
    {
        // Two 8-bit channels per multiply; alpha is 0..256.
        uint a = (uint)from, b = (uint)to, inverse = 256 - alpha;
        uint redBlue = (((a & 0x00FF00FF) * inverse + (b & 0x00FF00FF) * alpha) >> 8) & 0x00FF00FF;
        uint green = (((a & 0x0000FF00) >> 8) * inverse + ((b & 0x0000FF00) >> 8) * alpha) & 0x0000FF00;
        return (int)(0xFF000000 | redBlue | green);
    }

    private List<Int32Rect> GetMonitors()
    {
        var monitors = new List<Int32Rect>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr _, IntPtr _, ref NativeRect r, IntPtr _) =>
        {
            monitors.Add(new Int32Rect(r.Left - _left, r.Top - _top, r.Right - r.Left, r.Bottom - r.Top));
            return true;
        }, IntPtr.Zero);
        return monitors;
    }

    /// <summary>Renders the image the way Windows' "Fill" style does: cropped to cover each monitor.</summary>
    private int[]? LoadPixels(string? path, List<Int32Rect> monitors)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) || monitors.Count == 0) return null;
        try
        {
            using var stream = new MemoryStream(File.ReadAllBytes(path!), writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.DecodePixelWidth = monitors.Max(m => m.Width);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();

            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, _width, _height));
                foreach (Int32Rect m in monitors)
                {
                    double scale = Math.Max(m.Width / (double)image.PixelWidth, m.Height / (double)image.PixelHeight);
                    double w = image.PixelWidth * scale;
                    double h = image.PixelHeight * scale;
                    dc.PushClip(new RectangleGeometry(new Rect(m.X, m.Y, m.Width, m.Height)));
                    dc.DrawImage(image, new Rect(m.X + (m.Width - w) * 0.5, m.Y + (m.Height - h) * 0.5, w, h));
                    dc.Pop();
                }
            }
            var target = new RenderTargetBitmap(_width, _height, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            var pixels = new int[_width * _height];
            target.CopyPixels(pixels, _width * 4, 0);
            return pixels;
        }
        catch
        {
            return null;
        }
    }

    private bool CreateBackBuffer()
    {
        _backDc = CreateCompatibleDC(IntPtr.Zero);
        if (_backDc == IntPtr.Zero) return false;
        var info = new BitmapInfo
        {
            bmiHeader = new BitmapInfoHeader
            {
                biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                biWidth = _width,
                biHeight = -_height, // top-down, matches WPF row order
                biPlanes = 1,
                biBitCount = 32
            }
        };
        _backDib = CreateDIBSection(_backDc, ref info, DibRgbColors, out _backBits, IntPtr.Zero, 0);
        if (_backDib == IntPtr.Zero) return false;
        _backPrev = SelectObject(_backDc, _backDib);
        return true;
    }
}
