using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Applies real Windows 11 DWM Acrylic blur-behind (SetWindowCompositionAttribute) clipped cleanly
/// via Win32 SetWindowRgn to the exact physical pixel corner radius of the WPF capsule/card so
/// there is NEVER a conflicting outer square or 8px double-border artifact.
/// </summary>
public static class AuraGlassBackdrop
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpDoNotRound = 1;
    private const int WcaAccentPolicy = 19;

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
