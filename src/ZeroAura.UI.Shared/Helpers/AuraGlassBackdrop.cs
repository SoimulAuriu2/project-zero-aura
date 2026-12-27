using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Applies real Windows 11 DWM Acrylic blur-behind (SetWindowCompositionAttribute) clipped cleanly
/// via Win32 SetWindowRgn to the exact physical pixel corner radius of the WPF capsule/card so
/// there is NEVER a conflicting outer square or 8px double-border artifact.
/// </summary>
public static class AuraGlassBackdrop
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaTransitionsForceDisabled = 3;
    private const int DwmwcpDoNotRound = 1;
    private const int DwmwcpRound = 2;
    private const int DwmsbtDisable = 1;
    private const int DwmsbtTransientWindow = 3; // Native Windows 11 Acrylic
    private const int WcaAccentPolicy = 19;

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    private const int GwlStyle = -16;
    private const long WsSysMenu = 0x00080000L;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    private static IntPtr GetWindowStyle(IntPtr hwnd) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, GwlStyle) : new IntPtr(GetWindowLong32(hwnd, GwlStyle));

    private static void SetWindowStyle(IntPtr hwnd, IntPtr style)
    {
        if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, GwlStyle, style);
        else SetWindowLong32(hwnd, GwlStyle, style.ToInt32());
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    private enum AccentState
    {
        AccentDisabled = 0,
        AccentEnableGradient = 1,
        AccentEnableTransparentGradient = 2,
        AccentEnableBlurBehind = 3,
        AccentEnableAcrylicBlurBehind = 4
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public AccentState AccentState;
        public int AccentFlags;
        public uint GradientColor; // 0xAABBGGRR
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, [MarshalAs(UnmanagedType.Bool)] bool bRedraw);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    public static void ApplyAcrylic(Window window, Color tintColor, double opacity, bool reducedTransparency, double cornerRadiusDip = 20.0)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            // Tell DWM NOT to apply its own 8px border rounding so SetWindowRgn defines one exact smooth curve.
            int cornerPref = DwmwcpDoNotRound;
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));

            byte alpha = reducedTransparency
                ? (byte)245
                : (byte)Math.Max(18, Math.Min(210, Math.Round(opacity * 140)));

            uint abgr = ((uint)alpha << 24) | ((uint)tintColor.B << 16) | ((uint)tintColor.G << 8) | tintColor.R;

            var accent = new AccentPolicy
            {
                AccentState = reducedTransparency ? AccentState.AccentDisabled : AccentState.AccentEnableAcrylicBlurBehind,
                AccentFlags = 0, // zero extra border frame lines drawn by DWM
                GradientColor = abgr,
                AnimationId = 0
            };

            int size = Marshal.SizeOf<AccentPolicy>();
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, fDeleteOld: false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = WcaAccentPolicy,
                    Data = ptr,
                    SizeOfData = size
                };
                SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }

            UpdateRoundedRegion(window, cornerRadiusDip);
        }
        catch
        {
            // Non-fatal fallback
        }
    }

    public static void UpdateRoundedRegion(Window window, double cornerRadiusDip)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            double w = window.ActualWidth;
            double h = window.ActualHeight;
            if (w <= 0 || h <= 0) return;

            var dpi = VisualTreeHelper.GetDpi(window);
            int physW = Math.Max(1, (int)Math.Round(w * dpi.DpiScaleX));
            int physH = Math.Max(1, (int)Math.Round(h * dpi.DpiScaleY));
            int ellipse = Math.Max(2, (int)Math.Round(cornerRadiusDip * 2.0 * dpi.DpiScaleX));

            IntPtr rgn = CreateRoundRectRgn(0, 0, physW + 1, physH + 1, ellipse, ellipse);
            if (rgn == IntPtr.Zero) return;

            // On success, Windows owns the region handle; delete only on failure.
            if (SetWindowRgn(hwnd, rgn, bRedraw: true) == 0)
            {
                DeleteObject(rgn);
            }
        }
        catch
        {
            // Non-fatal
        }
    }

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
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hDC, int nWidth, int nHeight);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StretchBlt(
        IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
        IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, uint rop);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int mode);

    private const uint SrcCopy = 0x00CC0020;
    private const int ColorOnColor = 3;

    /// <summary>
    /// Captures a live desktop/screen region at 1/4 physical resolution (~120 KB) into a frozen opaque
    /// Bgr32 BitmapSource so WPF can apply hardware-accelerated Gaussian blur for true Apple Liquid Glass
    /// on Windows 11 24H2/25H2/26300 (where DWMSBT_TRANSIENTWINDOW is opaque grey and SWCA Acrylic is black).
    /// </summary>
    public static BitmapSource? CaptureLiveGlassBackdrop(int physX, int physY, int physW, int physH)
    {
        if (physW <= 0 || physH <= 0) return null;
        int dw = Math.Max(64, physW / 4);
        int dh = Math.Max(64, physH / 4);

        IntPtr screenDc = IntPtr.Zero;
        IntPtr memDc = IntPtr.Zero;
        IntPtr hBmp = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;
        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return null;
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return null;
            hBmp = CreateCompatibleBitmap(screenDc, dw, dh);
            if (hBmp == IntPtr.Zero) return null;
            oldObj = SelectObject(memDc, hBmp);

            SetStretchBltMode(memDc, ColorOnColor);
            if (!StretchBlt(memDc, 0, 0, dw, dh, screenDc, physX, physY, physW, physH, SrcCopy))
            {
                return null;
            }

            var raw = Imaging.CreateBitmapSourceFromHBitmap(
                hBmp,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            var opaque = new FormatConvertedBitmap(raw, PixelFormats.Bgr32, null, 0);
            opaque.Freeze();
            return opaque;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, oldObj);
            if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>
    /// Applies Windows 11 DWM backdrop/rounding attributes.
    /// Note: AuraStartMenuWindow now uses CaptureLiveGlassBackdrop + GPU BlurEffect for guaranteed
    /// translucent Liquid Glass across Windows 11 26300 where SWCA Acrylic renders black and DWMSBT is grey.
    /// </summary>
    public static void ApplyNativeLiquidGlass(Window window, bool isDark, bool reducedTransparency, double opacity = 0.88)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            // Strip WS_SYSMENU so Windows never paints a caption close button over our borderless glass surface.
            long style = GetWindowStyle(hwnd).ToInt64();
            long newStyle = style & ~WsSysMenu;
            if (newStyle != style)
            {
                SetWindowStyle(hwnd, new IntPtr(newStyle));
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
            }

            var src = HwndSource.FromHwnd(hwnd);
            if (src?.CompositionTarget != null)
            {
                src.CompositionTarget.BackgroundColor = Colors.Transparent;
            }

            var fullMargins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref fullMargins);

            int darkFlag = isDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkFlag, sizeof(int));

            // Disable DWM's built-in fade so our critically damped spring runs cleanly by itself.
            int transitionsDisabled = 1;
            DwmSetWindowAttribute(hwnd, DwmwaTransitionsForceDisabled, ref transitionsDisabled, sizeof(int));

            int cornerPref = DwmwcpRound;
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));

            // Subtle luminous specular glass hairline border (COLORREF 0x00BBGGRR)
            int borderColor = isDark ? 0x00786A5C : 0x00FFFFFF;
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColor, sizeof(int));

            // Disable Windows 11's heavy ~80% opaque grey luminosity layer.
            int backdropType = DwmsbtDisable;
            DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdropType, sizeof(int));

            double clamped = Math.Max(0.15, Math.Min(1.0, opacity));
            byte alpha;
            byte r, g, b;
            if (reducedTransparency)
            {
                alpha = 248;
                r = isDark ? (byte)0x14 : (byte)0xF6;
                g = isDark ? (byte)0x18 : (byte)0xF8;
                b = isDark ? (byte)0x22 : (byte)0xFC;
            }
            else if (isDark)
            {
                alpha = (byte)Math.Max(10, Math.Min(64, Math.Round(10 + clamped * 44)));
                r = 0x10; g = 0x17; b = 0x24;
            }
            else
            {
                alpha = (byte)Math.Max(28, Math.Min(108, Math.Round(28 + clamped * 64)));
                r = 0xF2; g = 0xF6; b = 0xFC;
            }

            uint abgr = ((uint)alpha << 24) | ((uint)b << 16) | ((uint)g << 8) | r;
            var accent = new AccentPolicy
            {
                AccentState = reducedTransparency ? AccentState.AccentDisabled : AccentState.AccentEnableAcrylicBlurBehind,
                AccentFlags = 2, // USE_GRADIENT_COLOR so Windows honors our low-alpha tint directly
                GradientColor = abgr,
                AnimationId = 0
            };

            int size = Marshal.SizeOf<AccentPolicy>();
            IntPtr ptr = Marshal.AllocHGlobal(size);
            int swcaResult;
            try
            {
                Marshal.StructureToPtr(accent, ptr, fDeleteOld: false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = WcaAccentPolicy,
                    Data = ptr,
                    SizeOfData = size
                };
                swcaResult = SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }

            if (!reducedTransparency && swcaResult == 0)
            {
                // Graceful fallback to native Acrylic if SetWindowCompositionAttribute is unavailable.
                int fallbackBackdrop = DwmsbtTransientWindow;
                DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref fallbackBackdrop, sizeof(int));
            }
        }
        catch
        {
            // Non-fatal fallback on older Windows builds
        }
    }

    public static void Disable(Window window)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            var accent = new AccentPolicy { AccentState = AccentState.AccentDisabled };
            int size = Marshal.SizeOf<AccentPolicy>();
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, fDeleteOld: false);
                var data = new WindowCompositionAttributeData { Attribute = WcaAccentPolicy, Data = ptr, SizeOfData = size };
                SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
            SetWindowRgn(hwnd, IntPtr.Zero, bRedraw: true);
        }
        catch { }
    }
}
