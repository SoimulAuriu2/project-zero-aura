using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZeroAura.AssetGen.Generators;

namespace ZeroAura.AssetGen;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Reliable headless rendering without GPU surface allocation limits at 4K
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        bool presetsOnly = args.Any(a => string.Equals(a, "--presets-only", StringComparison.OrdinalIgnoreCase));
        string assetsRoot = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) is string p && !string.IsNullOrWhiteSpace(p)
            ? Path.GetFullPath(p)
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "assets"));

        Console.WriteLine($"[ZeroAura.AssetGen] Generating original assets into: {assetsRoot}");
        Directory.CreateDirectory(assetsRoot);

        if (presetsOnly)
        {
            Console.WriteLine("  Regenerating the curated community .aurapreset packages ONLY...");
            CommunityPresetGenerator.Generate(assetsRoot);
            Console.WriteLine("[ZeroAura.AssetGen] Done.");
            return 0;
        }

        Console.WriteLine("  1/7 Generating brand identity, WinPE backdrop & avatars...");
        BrandGenerator.Generate(assetsRoot);

        Console.WriteLine("  2/7 Generating 4K/Laptop/LockScreen wallpapers with dithering...");
        WallpaperGenerator.Generate(assetsRoot);

        Console.WriteLine("  3/7 Generating 34 sculpted anodized multi-resolution icons (.ico + .svg)...");
        IconPackGenerator.Generate(assetsRoot);

        Console.WriteLine("  4/7 Synthesizing 6 studio-grade 44.1kHz stereo PCM sounds (.wav)...");
        SoundPackGenerator.Generate(assetsRoot);

        Console.WriteLine("  5/7 Generating native 32x32 BGRA cursor packs (AuraDark & AuraLight)...");
        CursorGenerator.Generate(assetsRoot);

        Console.WriteLine("  6/7 Writing theme manifests & rendering 1280x720 theme previews...");
        ThemeManifestAndPreviewGenerator.Generate(assetsRoot);

        Console.WriteLine("  7/7 Bundling the curated community .aurapreset packages...");
        CommunityPresetGenerator.Generate(assetsRoot);

        Console.WriteLine("[ZeroAura.AssetGen] Done.");
        return 0;
    }

    internal static Color Hex(string hex)
    {
        var obj = ColorConverter.ConvertFromString(hex);
        return obj is Color c ? c : Colors.Transparent;
    }

    internal static Color HexAlpha(string hex, byte alpha)
    {
        Color c = Hex(hex);
        return Color.FromArgb(alpha, c.R, c.G, c.B);
    }

    internal static BitmapSource RenderVisual(DrawingVisual visual, int width, int height, bool applyDither = false)
    {
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        if (!applyDither)
        {
            rtb.Freeze();
            return rtb;
        }

        // Convert to BGRA32 and add deterministic triangular-like dithering (±1.5 LSB) to eliminate gradient banding
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        rtb.CopyPixels(pixels, stride, 0);

        uint state = 0x9E3779B9u;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte a = pixels[i + 3];
            if (a == 0) continue;

            // Fast xorshift32 PRNG
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            int n1 = (int)(state & 0xFF) - 128;

            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            int n2 = (int)(state & 0xFF) - 128;

            int delta = (n1 + n2) / 140; // subtle -1..+1 LSB triangular dither
            pixels[i] = ClampByte(pixels[i] + delta);
            pixels[i + 1] = ClampByte(pixels[i + 1] + delta);
            pixels[i + 2] = ClampByte(pixels[i + 2] + delta);
        }

        var dithered = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        dithered.Freeze();
        return dithered;
    }

    private static byte ClampByte(int v) => (byte)(v < 0 ? 0 : (v > 255 ? 255 : v));

    internal static void SavePng(BitmapSource bmp, string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(fs);
    }

    internal static void SaveJpeg(BitmapSource bmp, string path, int quality = 92)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var encoder = new JpegBitmapEncoder { QualityLevel = quality };
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(fs);
    }

    internal static byte[] EncodePngBytes(BitmapSource bmp)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }
}
