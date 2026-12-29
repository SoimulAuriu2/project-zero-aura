using System.Runtime.InteropServices;
using System.Windows;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>Connected monitors in WPF units.</summary>
public static class ScreenAreas
{
    public sealed class Area
    {
        public Area(string device, Rect bounds, Rect work, bool isPrimary)
        {
            Device = device;
            Bounds = bounds;
            Work = work;
            IsPrimary = isPrimary;
        }

        public string Device { get; }
        public Rect Bounds { get; }
        public Rect Work { get; }
        public bool IsPrimary { get; }
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    public static List<Area> GetAll()
    {
        // The app is system-DPI aware, so Windows reports every monitor in this one scale.
        double scale = GetDpiForSystem() / 96.0;
        Rect ToDip(NativeRect r) => new(r.Left / scale, r.Top / scale, Math.Max(0, r.Right - r.Left) / scale, Math.Max(0, r.Bottom - r.Top) / scale);

        var areas = new List<Area>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfoW(monitor, ref info))
            {
                areas.Add(new Area(info.szDevice, ToDip(info.rcMonitor), ToDip(info.rcWork), (info.dwFlags & 1) != 0));
            }
            return true;
        }, IntPtr.Zero);
        return areas;
    }

    /// <summary>Moves <paramref name="item"/> fully onto the screen it overlaps most, or the nearest one when it is on none.</summary>
    public static Rect KeepVisible(Rect item, IReadOnlyList<Rect> screens)
    {
        if (screens.Count == 0) return item;
        Rect screen = screens
            .OrderByDescending(s => { Rect o = Rect.Intersect(s, item); return o.IsEmpty ? 0.0 : o.Width * o.Height; })
            .ThenBy(s => (new Point(s.X + s.Width / 2, s.Y + s.Height / 2) - new Point(item.X + item.Width / 2, item.Y + item.Height / 2)).LengthSquared)
            .First();
        return new Rect(
            Math.Max(screen.Left, Math.Min(screen.Right - item.Width, item.X)),
            Math.Max(screen.Top, Math.Min(screen.Bottom - item.Height, item.Y)),
            item.Width, item.Height);
    }
}
