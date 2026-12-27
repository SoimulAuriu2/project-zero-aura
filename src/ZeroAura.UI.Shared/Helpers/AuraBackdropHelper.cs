using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ZeroAura.Core.Models;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Applies native Windows 11 DWM rounded corners, immersive light/dark mode, and subtle hairline
/// border color WITHOUT extending glass margins into the client area (which causes duplicate native
/// min/max/close glyphs behind WPF WindowChrome custom caption buttons).
/// </summary>
public static class AuraBackdropHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwcpRound = 2;
    private const int DwmsbtNone = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RtlOsVersionInfo
    {
        public int OsVersionInfoSize;
        public int MajorVersion;
        public int MinorVersion;
        public int BuildNumber;
        public int PlatformId;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string CsdVersion;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [DllImport("ntdll.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int RtlGetVersion(ref RtlOsVersionInfo versionInfo);

    public static int GetWindowsBuildNumber()
    {
        try
        {
            var info = new RtlOsVersionInfo { OsVersionInfoSize = Marshal.SizeOf<RtlOsVersionInfo>() };
            if (RtlGetVersion(ref info) == 0)
            {
                return info.BuildNumber;
            }
        }
        catch
        {
            // Fall through to Environment.OSVersion.
        }
        return Environment.OSVersion.Version.Build;
    }

    public static void ApplyWindowBackdrop(
        Window window,
        bool isDark,
        AuraBackdropMode mode = AuraBackdropMode.Mica,
        bool reducedTransparency = false)
    {
        if (window == null)
        {
            return;
        }

        if (new WindowInteropHelper(window).Handle == IntPtr.Zero)
        {
            window.SourceInitialized += (_, _) => ApplyImmediate(window, isDark);
            return;
        }

        ApplyImmediate(window, isDark);
    }

    private static void ApplyImmediate(Window window, bool isDark)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            int build = GetWindowsBuildNumber();
            int darkFlag = isDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkFlag, sizeof(int));

            // Keep margins at zero so DWM never paints duplicate native min/max/close glyphs
            // behind custom WPF WindowChrome caption buttons.
            var zeroMargins = new Margins { Left = 0, Right = 0, Top = 0, Bottom = 0 };
            DwmExtendFrameIntoClientArea(hwnd, ref zeroMargins);

            if (build >= 22000)
            {
                int cornerPref = DwmwcpRound;
                DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));

                // COLORREF 0x00BBGGRR matching subtle theme hairline
                int borderColor = isDark ? 0x003C302B : 0x00D6E0E4;
                DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColor, sizeof(int));
            }

            if (build >= 22621)
            {
                int none = DwmsbtNone;
                DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref none, sizeof(int));
            }

            if (window.TryFindResource("AuraCanvasBrush") is Brush solidCanvas)
            {
                window.Background = solidCanvas;
            }
        }
        catch
        {
            if (window.TryFindResource("AuraCanvasBrush") is Brush fallback)
            {
                window.Background = fallback;
            }
        }
    }
}
