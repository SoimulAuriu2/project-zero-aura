using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using ZeroAura.Core.Design;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>The wallpaper's colors behind a spot on the desktop, read from a tiny copy that is kept until the wallpaper changes.</summary>
public static class WallpaperBehind
{
    private const int Cols = 6, Rows = 4;
    private static readonly object Gate = new();
    private static string? _key;
    private static Task<Shot?>? _shot;

    private static Shot? _frame; // of a video wallpaper, shown instead of the Windows one

    public static event Action? Changed;

    /// <summary>A Bgr32 frame to sample in place of the Windows wallpaper, or null to go back to it.</summary>
    public static void SetFrame(byte[]? pixels, int width, int height)
    {
        _frame = pixels == null ? null : new Shot { Pixels = pixels, Width = width, Height = height };
        Changed?.Invoke();
    }

    private sealed class Shot
    {
        public byte[] Pixels = Array.Empty<byte>();
        public int Width, Height;
    }

    /// <param name="area">In WPF units, like the monitor bounds.</param>
    public static async Task<AuraRgb[]?> CellsAsync(Rect area)
    {
        var center = new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
        var screens = ScreenAreas.GetAll();
        var screen = screens.FirstOrDefault(s => s.Bounds.Contains(center)) ?? screens.FirstOrDefault(s => s.IsPrimary);
        if (screen == null || area.Width <= 0 || area.Height <= 0) return null;

        Shot? shot = _frame ?? await Task.Run(() => LoadAsync());
        return shot == null ? null : Pick(shot.Pixels, shot.Width, shot.Height, screen.Bounds, area);
    }

    /// <summary>Samples a Bgr32 picture that fills the screen, centered, the way Windows shows it.</summary>
    // shortcut: assumes the "Fill" wallpaper fit and one picture for all monitors, use IDesktopWallpaper when others matter.
    public static AuraRgb[] Pick(byte[] pixels, int width, int height, Rect screen, Rect area)
    {
        double scale = Math.Max(screen.Width / width, screen.Height / height);
        double left = screen.X + (screen.Width - width * scale) / 2, top = screen.Y + (screen.Height - height * scale) / 2;
        var cells = new AuraRgb[Cols * Rows];
        for (int i = 0; i < cells.Length; i++)
        {
            double x = area.X + area.Width * (i % Cols + 0.5) / Cols, y = area.Y + area.Height * (i / Cols + 0.5) / Rows;
            int px = Math.Max(0, Math.Min(width - 1, (int)((x - left) / scale)));
            int py = Math.Max(0, Math.Min(height - 1, (int)((y - top) / scale)));
            int p = (py * width + px) * 4;
            cells[i] = new AuraRgb(255, pixels[p + 2], pixels[p + 1], pixels[p]);
        }
        return cells;
    }

    private static Task<Shot?> LoadAsync()
    {
        string? path = null, color = null;
        try
        {
            using var desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            path = desktop?.GetValue("WallPaper") as string;
            using var colors = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors");
            color = colors?.GetValue("Background") as string;
        }
        catch { }

        bool hasFile = !string.IsNullOrWhiteSpace(path) && File.Exists(path);
        string key = hasFile ? path + "|" + File.GetLastWriteTimeUtc(path!).Ticks : "color|" + color;
        lock (Gate)
        {
            if (key != _key || _shot == null)
            {
                _key = key;
                _shot = Task.Run(() => hasFile ? Decode(path!) : FromColor(color));
            }
            return _shot;
        }
    }

    private static Shot? Decode(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 96;
            image.StreamSource = file;
            image.EndInit();
            var small = new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
            var shot = new Shot { Width = small.PixelWidth, Height = small.PixelHeight, Pixels = new byte[small.PixelWidth * small.PixelHeight * 4] };
            small.CopyPixels(shot.Pixels, shot.Width * 4, 0);
            return shot;
        }
        catch { return null; }
    }

    private static Shot? FromColor(string? rgb)
    {
        var parts = (rgb ?? string.Empty).Split(' ');
        if (parts.Length != 3) return null;
        var px = new byte[4];
        for (int i = 0; i < 3; i++)
        {
            if (!byte.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out px[2 - i])) return null;
        }
        return new Shot { Width = 1, Height = 1, Pixels = px };
    }
}
