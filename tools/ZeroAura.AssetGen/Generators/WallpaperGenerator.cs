using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;

namespace ZeroAura.AssetGen.Generators;

/// <summary>
/// Curated 4K (3840x2160) photography wallpaper fetcher using free, high-resolution Unsplash
/// landscape photographs (cached under assets/wallpapers/cache/ for instant offline rebuilds).
/// Every image is center-cropped to crisp 3840x2160 (4K), 2560x1600 (laptop), and 640x360 (thumb)
/// PNGs so existing manifests, previews, and .aurapreset packages work identically.
/// </summary>
internal static class WallpaperGenerator
{
    private sealed record PhotoSpec(
        string Id,
        string Name,
        string Category,
        string Description,
        string[] Tags,
        bool IsLockScreen,
        string UnsplashPhotoId,
        string FallbackHexA,
        string FallbackHexB);

    private static readonly PhotoSpec[] Specs =
    [
        // Light desktop (airy, calm, bright)
        new("aura-light-horizon", "Alpine Dawn", "Light", "Serene snow-dusted alpine peaks wrapped in soft morning ivory mist.", ["light", "alpine", "ivory", "snow"], false,
            "photo-1491002052546-bf38f186af56", "#F4F2EE", "#C9D3DF"),
        new("aura-light-alabaster", "Alabaster Clouds", "Light", "Clean pale daylight cloudscape with quiet depth and effortless negative space.", ["light", "clouds", "pearl", "minimal"], false,
            "photo-1513002749550-c59d786b8e6c", "#F0F2F6", "#CAD5E2"),
        new("aura-light-glacier-pearl", "Coastal Daylight", "Light", "Tranquil sunlit ocean horizon blending pearl foam into pale cyan water.", ["light", "ocean", "cyan", "calm"], false,
            "photo-1507525428034-b723cf961d3e", "#EAF2F6", "#B7D0DC"),

        // Dark desktop (flagship moody photography)
        new("aura-dark-obsidian-veil", "Obsidian Peaks", "Dark", "Crisp starry night over dramatic alpine peaks in deep slate and graphite tones.", ["dark", "flagship", "mountain", "night"], false,
            "photo-1519681393784-d120267933ba", "#0F1420", "#2A3A54"),
        new("aura-dark-nocturne-arc", "Midnight Ridge", "Dark", "Layered mountain silhouettes fading into quiet midnight atmospheric fog.", ["dark", "ridge", "fog", "minimal"], false,
            "photo-1477346611705-65d1883cee1e", "#0D131D", "#223346"),
        new("aura-dark-aurora-slate", "Slate Ocean", "Dark", "Dark textured ocean surface bathed in cool slate-blue overcast light.", ["dark", "ocean", "slate", "minimal"], false,
            "photo-1518837695005-2083093ee35b", "#0C141F", "#1F3548"),

        // Local artwork: no Unsplash ID, the 4K PNG in the repo is the master
        new("aura-dark-azure-folds", "Azure Folds", "Dark", "Flowing steel-blue ribbons unfolding from deep midnight darkness.", ["dark", "abstract", "blue", "folds"], false,
            "", "#0F1420", "#2A3A54"),
        new("aura-dark-graphite-folds", "Graphite Folds", "Dark", "Smooth graphite curves edged with thin silver light.", ["dark", "abstract", "graphite", "folds"], false,
            "", "#0F1420", "#2A3A54"),

        // Lavender desktop
        new("aura-lavender-silk", "Lavender Clouds", "Lavender", "Soft pastel clouds glowing in muted pearl, blush, and wisteria tones.", ["lavender", "clouds", "pastel", "soft"], false,
            "photo-1517483000871-1dbf64a6e1c6", "#EFEAF7", "#C6BBE0"),
        new("aura-lavender-dusk", "Twilight Horizon", "Lavender", "Dreamy twilight valley veiled in soft lavender haze and distant ridges.", ["lavender", "twilight", "valley", "calm"], false,
            "photo-1500534314209-a25ddb2bd429", "#3B3154", "#8B7CAE"),
        new("aura-lavender-amethyst-veil", "Amethyst Night", "Lavender", "Deep violet atmospheric expanse evoking serene late-evening calm.", ["lavender", "violet", "night", "dark"], false,
            "photo-1511447333015-45b65e60f6d5", "#1A142C", "#4A3A72"),

        // Neutral desktop
        new("aura-neutral-mist", "Silver Ridge", "Neutral", "Balanced cool snow-covered ridges crafted for distraction-free focus.", ["neutral", "silver", "mountain", "minimal"], false,
            "photo-1486870591958-9b9d0d1dda99", "#DFE4EA", "#A8B2C0"),
        new("aura-neutral-monolith", "Monolith Fog", "Neutral", "Minimal monochrome mountain peak disappearing cleanly into mist.", ["neutral", "monochrome", "fog", "calm"], false,
            "photo-1483728642387-6c3bdd6c93e5", "#242A34", "#556072"),

        // Lock Screens (open calm sky behind Windows 11 clock)
        new("lockscreen-aura-light", "Daylight Calm Lock", "Lock Screen", "Airy open sky composed for crisp Windows 11 lock screen clock legibility.", ["lockscreen", "light", "sky"], true,
            "photo-1499346030926-9a72daac6c63", "#EFF3F8", "#C8D5E6"),
        new("lockscreen-aura-dark", "Alpine Dusk Lock", "Lock Screen", "Dramatic mountain crest anchored beneath generous dusk sky for the clock.", ["lockscreen", "dark", "alpine"], true,
            "photo-1464822759023-fed622ff2c3b", "#131926", "#31425C"),
        new("lockscreen-aura-lavender", "Misty Horizon Lock", "Lock Screen", "Quiet muted clouds framing the Windows 11 clock without visual clutter.", ["lockscreen", "lavender", "clouds"], true,
            "photo-1534088568595-a066f410bcda", "#464362", "#8E8AA8")
    ];

    public static void Generate(string assetsRoot)
    {
        string dir4K = Path.Combine(assetsRoot, "wallpapers", "4k");
        string dirLaptop = Path.Combine(assetsRoot, "wallpapers", "laptop");
        string dirLock = Path.Combine(assetsRoot, "wallpapers", "lockscreen");
        string dirThumb = Path.Combine(assetsRoot, "wallpapers", "thumbnails");
        string dirCache = Path.Combine(assetsRoot, "wallpapers", "cache");

        Directory.CreateDirectory(dir4K);
        Directory.CreateDirectory(dirLaptop);
        Directory.CreateDirectory(dirLock);
        Directory.CreateDirectory(dirThumb);
        Directory.CreateDirectory(dirCache);

        var catalog = new WallpaperCatalog
        {
            SchemaVersion = "1.0",
            CollectionName = "ZERO AURA Curated 4K Collection"
        };

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "ZeroAuraAssetGen/1.0");

        foreach (var spec in Specs)
        {
            string cachePath = spec.UnsplashPhotoId.Length == 0
                ? Path.Combine(dir4K, $"{spec.Id}.png")
                : Path.Combine(dirCache, $"{spec.Id}.jpg");
            BitmapSource? master4K = LoadOrDownload4K(http, spec, cachePath);

            if (master4K == null)
            {
                Console.WriteLine($"      [offline fallback] gradient for {spec.Id}");
                master4K = RenderFallbackGradient(spec.FallbackHexA, spec.FallbackHexB, 3840, 2160);
            }

            if (spec.IsLockScreen)
            {
                string lockPath = Path.Combine(dirLock, $"{spec.Id}.png");
                string thumbPath = Path.Combine(dirThumb, $"{spec.Id}.png");
                Program.SavePng(master4K, lockPath);
                Program.SavePng(ResizeCrop(master4K, 640, 360), thumbPath);

                catalog.Wallpapers.Add(new WallpaperEntry
                {
                    Id = spec.Id, Name = spec.Name, Category = spec.Category, Description = spec.Description,
                    Path4K = $"wallpapers/lockscreen/{spec.Id}.png",
                    PathLaptop = $"wallpapers/lockscreen/{spec.Id}.png",
                    ThumbnailPath = $"wallpapers/thumbnails/{spec.Id}.png",
                    Tags = [.. spec.Tags], IsLockScreen = true
                });
            }
            else
            {
                string path4K = Path.Combine(dir4K, $"{spec.Id}.png");
                string pathLaptop = Path.Combine(dirLaptop, $"{spec.Id}.png");
                string thumbPath = Path.Combine(dirThumb, $"{spec.Id}.png");

                Program.SavePng(master4K, path4K);
                Program.SavePng(ResizeCrop(master4K, 2560, 1600), pathLaptop);
                Program.SavePng(ResizeCrop(master4K, 640, 360), thumbPath);

                catalog.Wallpapers.Add(new WallpaperEntry
                {
                    Id = spec.Id, Name = spec.Name, Category = spec.Category, Description = spec.Description,
                    Path4K = $"wallpapers/4k/{spec.Id}.png",
                    PathLaptop = $"wallpapers/laptop/{spec.Id}.png",
                    ThumbnailPath = $"wallpapers/thumbnails/{spec.Id}.png",
                    Tags = [.. spec.Tags], IsLockScreen = false
                });
            }

            Console.WriteLine($"      ready 4K photo: {spec.Id} ({spec.Name})");
        }

        AuraJson.WriteFile(Path.Combine(assetsRoot, "wallpapers", "wallpapers.json"), catalog);
    }

    private static BitmapSource? LoadOrDownload4K(HttpClient http, PhotoSpec spec, string cachePath)
    {
        try
        {
            if (!File.Exists(cachePath) || new FileInfo(cachePath).Length < 30_000)
            {
                string url = $"https://images.unsplash.com/{spec.UnsplashPhotoId}?fm=jpg&fit=crop&w=3840&h=2160&q=88";
                byte[] bytes = http.GetByteArrayAsync(url).GetAwaiter().GetResult();
                if (bytes.Length < 30_000) return null;
                File.WriteAllBytes(cachePath, bytes);
            }

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(cachePath, UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();

            return bmp.PixelWidth == 3840 && bmp.PixelHeight == 2160 ? bmp : ResizeCrop(bmp, 3840, 2160);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"      [warn] failed {spec.Id}: {ex.Message}");
            return null;
        }
    }

    private static BitmapSource ResizeCrop(BitmapSource src, int targetW, int targetH)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            double scale = Math.Max((double)targetW / src.PixelWidth, (double)targetH / src.PixelHeight);
            double drawW = src.PixelWidth * scale;
            double drawH = src.PixelHeight * scale;
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            dc.DrawImage(src, new Rect((targetW - drawW) * 0.5, (targetH - drawH) * 0.5, drawW, drawH));
        }

        var rtb = new RenderTargetBitmap(targetW, targetH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    private static BitmapSource RenderFallbackGradient(string hexA, string hexB, int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var grad = new LinearGradientBrush(Program.Hex(hexA), Program.Hex(hexB), new Point(0, 0), new Point(1, 1));
            dc.DrawRectangle(grad, null, new Rect(0, 0, width, height));
        }
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }
}
