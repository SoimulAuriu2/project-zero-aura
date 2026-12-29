using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>The user's own wallpapers: copies kept on this PC only, so they survive the original being moved.</summary>
public sealed class LocalWallpaperStore
{
    private static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp" };
    private readonly string _dir;

    public LocalWallpaperStore(string dir) => _dir = dir;

    public IReadOnlyList<string> List()
    {
        if (!Directory.Exists(_dir)) return Array.Empty<string>();
        return new DirectoryInfo(_dir).GetFiles()
            .Where(f => Extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(f => f.CreationTimeUtc)
            .Select(f => f.FullName)
            .ToList();
    }

    /// <summary>Copies an image in and returns its new path. Throws when Windows cannot read the image.</summary>
    public string Import(string sourcePath)
    {
        string ext = Path.GetExtension(sourcePath);
        if (!Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException("Use a PNG, JPG or BMP image.");
        using (var check = File.OpenRead(sourcePath))
        {
            if (BitmapDecoder.Create(check, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.Count == 0) throw new InvalidDataException("The image is empty.");
        }

        long length = new FileInfo(sourcePath).Length;
        string? same = List().FirstOrDefault(p => new FileInfo(p).Length == length && File.ReadAllBytes(p).SequenceEqual(File.ReadAllBytes(sourcePath)));
        if (same != null) return same;

        Directory.CreateDirectory(_dir);
        string name = Path.GetFileNameWithoutExtension(sourcePath);
        string dest = Path.Combine(_dir, name + ext);
        for (int i = 2; File.Exists(dest); i++) dest = Path.Combine(_dir, $"{name} ({i}){ext}");
        File.Copy(sourcePath, dest);
        return dest;
    }

    public void Remove(string path)
    {
        if (!List().Contains(path, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("Not one of your wallpapers.");
        File.Delete(path);
    }

    /// <summary>Re-encodes an image without its metadata (photos can carry the GPS position), scaled down to <paramref name="maxWidth"/>.</summary>
    public static void SaveCleanJpeg(string sourcePath, string destPath, int maxWidth)
    {
        BitmapSource image;
        using (var input = File.OpenRead(sourcePath))
        {
            image = BitmapDecoder.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        }
        if (image.PixelWidth > maxWidth)
        {
            double scale = maxWidth / (double)image.PixelWidth;
            image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        }
        var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
        // Only the pixels: BitmapFrame.Create(BitmapSource) on a decoded frame would copy its metadata.
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0), null, null, null));
        using var output = File.Create(destPath);
        encoder.Save(output);
    }
}
