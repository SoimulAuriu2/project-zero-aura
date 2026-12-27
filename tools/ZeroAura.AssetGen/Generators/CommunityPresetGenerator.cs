using System.IO;
using System.IO.Compression;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;

namespace ZeroAura.AssetGen.Generators;

/// <summary>
/// Generates 5 curated portable .aurapreset ZIP bundles under assets/presets/community/.
/// Each bundle embeds preset.json, preview.png, and assets/wallpaper.png so presets share
/// cleanly across PCs with zero broken references.
/// </summary>
internal static class CommunityPresetGenerator
{
    public static void Generate(string assetsRoot)
    {
        string outDir = Path.Combine(assetsRoot, "presets", "community");
        Directory.CreateDirectory(outDir);

        var presets = new (AuraPresetManifest Manifest, string WallpaperRel, string PreviewRel)[]
        {
            (new AuraPresetManifest
            {
                Id = "midnight-studio",
                Name = "Midnight Studio",
                Author = "ZERO AURA Team",
                Description = "Flagship deep slate graphite workspace with ice-blue accents, minimal centered taskbar, and soft ambient clock.",
                Source = "Community",
                Tags = ["dark", "flagship", "minimal", "focus"],
                ThemeId = "aura-dark",
                AppearanceMode = "Dark",
                AccentHex = "#82ACD9",
                WallpaperId = "aura-dark-obsidian-veil",
                WallpaperTransition = "Grow",
                IconMode = "ZeroAura",
                IconTintHex = "Default",
                CursorScheme = "W11ConceptDark",
                EnableSounds = true,
                Taskbar = new AuraTaskbarConfig { Style = "MinimalTranslucent", AlignCenter = true, HideSearch = true, HideTaskView = true, HideWidgets = true },
                FontFamily = "Segoe UI Variable Display, Segoe UI",
                Widgets = new AuraWidgetConfig { Enabled = true, ShowClock = true, ShowSystemStats = true, ClockX = 48, ClockY = 48, StatsX = 48, StatsY = 176 }
            }, "wallpapers/laptop/aura-dark-obsidian-veil.png", "wallpapers/thumbnails/aura-dark-obsidian-veil.png"),

            (new AuraPresetManifest
            {
                Id = "nordic-ivory",
                Name = "Nordic Ivory",
                Author = "ZERO AURA Team",
                Description = "Warm airy daylight setup pairing Horizon Ivory artwork with calm steel-blue icons and crisp light cursors.",
                Source = "Community",
                Tags = ["light", "ivory", "calm", "daylight"],
                ThemeId = "aura-light",
                AppearanceMode = "Light",
                AccentHex = "#4275A0",
                WallpaperId = "aura-light-horizon",
                WallpaperTransition = "Wipe",
                IconMode = "ZeroAura",
                IconTintHex = "#5E8AB4",
                CursorScheme = "W11ConceptLight",
                EnableSounds = true,
                Taskbar = new AuraTaskbarConfig { Style = "Classic", AlignCenter = false, HideSearch = false, HideTaskView = false, HideWidgets = true },
                FontFamily = "Segoe UI Variable Display, Segoe UI",
                Widgets = new AuraWidgetConfig { Enabled = true, ShowClock = true, ShowSystemStats = false, ClockX = 48, ClockY = 48, StatsX = 48, StatsY = 176 }
            }, "wallpapers/laptop/aura-light-horizon.png", "wallpapers/thumbnails/aura-light-horizon.png"),

            (new AuraPresetManifest
            {
                Id = "lavender-dusk",
                Name = "Lavender Dusk",
                Author = "ZERO AURA Team",
                Description = "Soft wisteria pearl surfaces with muted lavender anodized icons and tranquil twilight curves.",
                Source = "Community",
                Tags = ["lavender", "pearl", "calm", "aesthetic"],
                ThemeId = "aura-lavender",
                AppearanceMode = "Light",
                AccentHex = "#6E5E9C",
                WallpaperId = "aura-lavender-dusk",
                WallpaperTransition = "Wave",
                IconMode = "ZeroAura",
                IconTintHex = "#8E7CC3",
                CursorScheme = "W11ConceptLight",
                EnableSounds = true,
                Taskbar = new AuraTaskbarConfig { Style = "MinimalTranslucent", AlignCenter = true, HideSearch = true, HideTaskView = true, HideWidgets = true },
                FontFamily = "Segoe UI Variable Text, Segoe UI",
                Widgets = new AuraWidgetConfig { Enabled = true, ShowClock = true, ShowSystemStats = false, ClockX = 48, ClockY = 48, StatsX = 48, StatsY = 176 }
            }, "wallpapers/laptop/aura-lavender-dusk.png", "wallpapers/thumbnails/aura-lavender-dusk.png"),

            (new AuraPresetManifest
            {
                Id = "obsidian-minimal",
                Name = "Obsidian Minimal",
                Author = "ZERO AURA Team",
                Description = "Ultra-clean monochrome titanium icons, hidden taskbar clutter, zero widgets, and serene Nocturne geometry.",
                Source = "Community",
                Tags = ["dark", "monochrome", "clean", "dock"],
                ThemeId = "aura-dark",
                AppearanceMode = "Dark",
                AccentHex = "#5899A8",
                WallpaperId = "aura-dark-nocturne-arc",
                WallpaperTransition = "Center",
                IconMode = "ZeroAura",
                IconTintHex = "#808080",
                CursorScheme = "W11ConceptDark",
                EnableSounds = false,
                Taskbar = new AuraTaskbarConfig { Style = "FloatingDock", AlignCenter = true, HideSearch = true, HideTaskView = true, HideWidgets = true },
                FontFamily = "Cascadia Mono, Consolas",
                Widgets = new AuraWidgetConfig { Enabled = false, ShowClock = true, ShowSystemStats = false, ClockX = 48, ClockY = 48, StatsX = 48, StatsY = 176 }
            }, "wallpapers/laptop/aura-dark-nocturne-arc.png", "wallpapers/thumbnails/aura-dark-nocturne-arc.png"),

            (new AuraPresetManifest
            {
                Id = "arctic-cyan-focus",
                Name = "Arctic Cyan Focus",
                Author = "ZERO AURA Team",
                Description = "Cool muted cyan accents over Graphite Mist with live desktop stats and dark precision cursors.",
                Source = "Community",
                Tags = ["dark", "cyan", "productivity", "widgets"],
                ThemeId = "aura-dark",
                AppearanceMode = "Dark",
                AccentHex = "#63A9BA",
                WallpaperId = "aura-neutral-monolith",
                WallpaperTransition = "Outer",
                IconMode = "ZeroAura",
                IconTintHex = "#4EA8BE",
                CursorScheme = "W11ConceptDark",
                EnableSounds = true,
                Taskbar = new AuraTaskbarConfig { Style = "MinimalTranslucent", AlignCenter = true, HideSearch = true, HideTaskView = true, HideWidgets = true },
                FontFamily = "Segoe UI Variable Display, Segoe UI",
                Widgets = new AuraWidgetConfig { Enabled = true, ShowClock = true, ShowSystemStats = true, ClockX = 48, ClockY = 48, StatsX = 48, StatsY = 176 }
            }, "wallpapers/laptop/aura-neutral-monolith.png", "wallpapers/thumbnails/aura-neutral-monolith.png")
        };

        foreach (var (manifest, wallRel, prevRel) in presets)
        {
            manifest.CreatedUtc = "2026-12-27T00:00:00Z";
            manifest.EmbeddedWallpaperFile = "assets/wallpaper.png";
            string zipPath = Path.Combine(outDir, $"{manifest.Id}.aurapreset");
            if (File.Exists(zipPath)) File.Delete(zipPath);

            using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

            var jsonEntry = zip.CreateEntry("preset.json", CompressionLevel.Optimal);
            using (var sw = new StreamWriter(jsonEntry.Open(), new System.Text.UTF8Encoding(false)))
            {
                sw.Write(AuraJson.Serialize(manifest));
            }

            string wallPath = Path.Combine(assetsRoot, wallRel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(wallPath))
            {
                zip.CreateEntryFromFile(wallPath, "assets/wallpaper.png", CompressionLevel.Fastest);
            }

            string prevPath = Path.Combine(assetsRoot, prevRel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(prevPath))
            {
                zip.CreateEntryFromFile(prevPath, "preview.png", CompressionLevel.Fastest);
            }
        }
    }
}
