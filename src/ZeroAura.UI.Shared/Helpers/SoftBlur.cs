using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Blurs a small screenshot on any thread. Three box passes look the same as a Gaussian blur,
/// and unlike WPF's BlurEffect they don't need the UI thread.
/// </summary>
public static class SoftBlur
{
    private const int Passes = 3;

    /// <param name="radius">The radius a WPF BlurEffect would have; it spreads over a third of that.</param>
    public static BitmapSource Apply(BitmapSource source, double radius)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        var image = source.Format == PixelFormats.Bgr32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);
        var a = new byte[w * h * 4];
        image.CopyPixels(a, w * 4, 0);
        double sigma = radius / 3.0;
        int reach = (int)Math.Round((Math.Sqrt(12.0 * sigma * sigma / Passes + 1.0) - 1.0) / 2.0);
        if (reach > 0)
        {
            var b = new byte[a.Length];
            for (int pass = 0; pass < Passes; pass++)
            {
                for (int y = 0; y < h; y++) Line(a, b, y * w * 4, 4, w, reach);
                for (int x = 0; x < w; x++) Line(b, a, x * 4, w * 4, h, reach);
            }
        }
        var done = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, a, w * 4);
        done.Freeze();
        return done;
    }

    /// <summary>Averages each pixel with its neighbours along one row or column; the edge pixel repeats outside.</summary>
    private static void Line(byte[] from, byte[] to, int start, int step, int count, int reach)
    {
        int size = reach * 2 + 1, last = start + (count - 1) * step;
        for (int c = 0; c < 3; c++)
        {
            int sum = from[start + c] * reach;
            for (int i = 0; i <= reach; i++) sum += from[Math.Min(start + i * step, last) + c];
            for (int i = 0; i < count; i++)
            {
                int p = start + i * step;
                to[p + c] = (byte)((sum + reach) / size);
                sum += from[Math.Min(p + (reach + 1) * step, last) + c] - from[Math.Max(p - reach * step, start) + c];
            }
        }
    }
}
