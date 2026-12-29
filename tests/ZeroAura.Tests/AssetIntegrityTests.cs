using System.Buffers.Binary;
using System.Text;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;

namespace ZeroAura.Tests;

public sealed class AssetIntegrityTests
{
    [Fact]
    public void BrandAssets_ExistWithValidFormats()
    {
        string root = ThemeManifestValidationTests.GetAssetsRoot();
        string brandDir = Path.Combine(root, "brand");

        Assert.True(File.Exists(Path.Combine(brandDir, "zero-aura-logo-dark.svg")));
        Assert.True(File.Exists(Path.Combine(brandDir, "zero-aura-logo-light.svg")));
        Assert.Equal((512, 512), ReadPngDimensions(Path.Combine(brandDir, "zero-aura-logo-512.png")));
        Assert.Equal(7, ReadIcoFrameCount(Path.Combine(brandDir, "zero-aura.ico")));
        Assert.True(new FileInfo(Path.Combine(brandDir, "winpe-aura-bg.jpg")).Length > 20_000);
        Assert.Equal((512, 512), ReadPngDimensions(Path.Combine(brandDir, "user-avatar-light.png")));
        Assert.Equal((512, 512), ReadPngDimensions(Path.Combine(brandDir, "user-avatar-dark.png")));
        Assert.Equal((512, 512), ReadPngDimensions(Path.Combine(brandDir, "user-avatar-lavender.png")));
    }

    [Fact]
    public void WallpaperCatalog_AllImagesMatchExactResolutions()
    {
        string root = ThemeManifestValidationTests.GetAssetsRoot();
        var catalog = AuraJson.ReadFile<WallpaperCatalog>(Path.Combine(root, "wallpapers", "wallpapers.json"));

        Assert.Equal(16, catalog.Wallpapers.Count);

        foreach (var entry in catalog.Wallpapers)
        {
            string p4k = Path.Combine(root, entry.Path4K.Replace('/', Path.DirectorySeparatorChar));
            string pLaptop = Path.Combine(root, entry.PathLaptop.Replace('/', Path.DirectorySeparatorChar));
            string pThumb = Path.Combine(root, entry.ThumbnailPath.Replace('/', Path.DirectorySeparatorChar));

            Assert.Equal((3840, 2160), ReadPngDimensions(p4k));
            Assert.Equal((640, 360), ReadPngDimensions(pThumb));

            if (entry.IsLockScreen)
            {
                Assert.Equal((3840, 2160), ReadPngDimensions(pLaptop));
            }
            else
            {
                Assert.Equal((2560, 1600), ReadPngDimensions(pLaptop));
            }
        }
    }

    [Fact]
    public void IconPack_All34IconsHave7EmbeddedFramesAndSvgs()
    {
        string root = ThemeManifestValidationTests.GetAssetsRoot();
        var manifest = AuraJson.ReadFile<IconPackManifest>(Path.Combine(root, "icons", "icons.json"));

        Assert.Equal(34, manifest.Icons.Count);

        foreach (var icon in manifest.Icons)
        {
            string icoPath = Path.Combine(root, "icons", "aura-default", icon.FileName);
            string svgPath = Path.Combine(root, "icons", "svg", Path.ChangeExtension(icon.FileName, ".svg"));

            Assert.Equal(7, ReadIcoFrameCount(icoPath));
            Assert.True(File.Exists(svgPath), $"Missing SVG source for {icon.Key}");
        }
    }

    [Fact]
    public void SoundPack_All6WavsAreValidStereo44100PcmAndSafelyNormalized()
    {
        string root = ThemeManifestValidationTests.GetAssetsRoot();
        var manifest = AuraJson.ReadFile<SoundPackManifest>(Path.Combine(root, "sounds", "soundpack.json"));

        Assert.Equal(6, manifest.Events.Count);

        foreach (var ev in manifest.Events)
        {
            string wavPath = Path.Combine(root, "sounds", ev.FileName);
            byte[] data = File.ReadAllBytes(wavPath);

            Assert.True(data.Length > 44);
            Assert.Equal("RIFF", Encoding.ASCII.GetString(data, 0, 4));
            Assert.Equal("WAVE", Encoding.ASCII.GetString(data, 8, 4));
            Assert.Equal((short)1, BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(20, 2))); // PCM
            Assert.Equal((short)2, BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(22, 2))); // stereo
            Assert.Equal(44100, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(24, 4)));
            Assert.Equal((short)16, BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(34, 2))); // 16-bit

            short peak = 0;
            double energy = 0;
            for (int i = 44; i + 1 < data.Length; i += 2)
            {
                short sample = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(i, 2));
                int abs = sample == short.MinValue ? short.MaxValue : Math.Abs(sample);
                if (abs > peak) peak = (short)abs;
                energy += (double)abs * abs;
            }

            Assert.True(energy > 0, $"Sound '{ev.FileName}' is silent.");
            double peakNorm = peak / (double)short.MaxValue;
            Assert.InRange(peakNorm, 0.25, 0.85);
        }
    }

    [Fact]
    public void ThemePreviews_Are1280x720Pngs()
    {
        string root = ThemeManifestValidationTests.GetAssetsRoot();
        foreach (string id in new[] { "aura-light", "aura-dark", "aura-lavender" })
        {
            Assert.Equal((1280, 720), ReadPngDimensions(Path.Combine(root, "themes", id, "preview.png")));
        }
    }

    private static (int Width, int Height) ReadPngDimensions(string path)
    {
        Assert.True(File.Exists(path), $"PNG missing: {path}");
        using var fs = File.OpenRead(path);
        Span<byte> header = stackalloc byte[24];
        Assert.Equal(24, fs.Read(header));
        Assert.Equal(0x89, header[0]);
        Assert.Equal((byte)'P', header[1]);
        Assert.Equal((byte)'N', header[2]);
        Assert.Equal((byte)'G', header[3]);
        int width = BinaryPrimitives.ReadInt32BigEndian(header.Slice(16, 4));
        int height = BinaryPrimitives.ReadInt32BigEndian(header.Slice(20, 4));
        return (width, height);
    }

    private static int ReadIcoFrameCount(string path)
    {
        Assert.True(File.Exists(path), $"ICO missing: {path}");
        using var fs = File.OpenRead(path);
        Span<byte> header = stackalloc byte[6];
        Assert.Equal(6, fs.Read(header));
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(0, 2)));
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(2, 2)));
        return BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(4, 2));
    }
}
