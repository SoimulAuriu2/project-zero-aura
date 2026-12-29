using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;
using ZeroAura.UI.Shared.Controls;
using ZeroAura.UI.Shared.Helpers;
using Path = System.IO.Path;

namespace ZeroAura.AssetGen.Generators;

/// <summary>
/// Generates the curated portable .aurapreset ZIP bundles under assets/presets/community/.
/// Each bundle embeds preset.json, assets/wallpaper.png and a preview.png drawn with the real widgets and dock,
/// so the card shows the desktop the preset produces.
/// </summary>
internal static class CommunityPresetGenerator
{
    // Every layout below is placed on this screen. The app refits it to the user's own screen.
    private const double ScreenWidth = 1536;
    private const double ScreenHeight = 864;
    private const string Display = "Segoe UI Variable Display, Segoe UI";
    private const string Text = "Segoe UI Variable Text, Segoe UI";

    private static readonly AuraPresetManifest[] Presets =
    [
        Make("midnight-studio", "Midnight Studio",
            "Steel-blue folds on near-black, a glass dock, and one quiet column on the right.",
            ["dark", "blue", "dock"], "aura-dark", "#82ACD9", "#82ACD9", "aura-dark-azure-folds", "Grow", Dock(), Display,
            new AuraWidgetConfig { ShowAnalogClock = true, AnalogClockX = 1257, AnalogClockY = 208, ShowWeather = true, WeatherX = 1240, WeatherY = 434, Opacity = 0.62 }),

        Make("nordic-ivory", "Nordic Ivory",
            "Snow, fog and pine. White glass in the empty sky and a classic left-aligned taskbar.",
            ["light", "calm", "taskbar"], "aura-light", "#4275A0", "#82ACD9", "aura-light-horizon", "Wipe", Bar(centered: false), Text,
            new AuraWidgetConfig { ShowCalendar = true, CalendarX = 1196, CalendarY = 34, ShowWeather = true, WeatherX = 954, WeatherY = 34, Opacity = 0.72 }),

        Make("graphite-mono", "Graphite Mono",
            "Pure monochrome. Silver accent, titanium icons, one clock, nothing else.",
            ["dark", "monochrome", "minimal"], "aura-dark", "#B5BDC9", "#808080", "aura-dark-graphite-folds", "Center", Dock(), Display,
            new AuraWidgetConfig { ShowClock = true, ClockX = 1274, ClockY = 34, Opacity = 0.0 }, sounds: false),

        Make("sage-morning", "Sage Morning",
            "Layered hills under a peach sky with a muted green accent and a light dock.",
            ["light", "green", "dock"], "aura-light", "#4A7365", "#5E8A78", "aura-lavender-dusk", "Wave", Dock(), Text,
            new AuraWidgetConfig { ShowAnalogClock = true, AnalogClockX = 654, AnalogClockY = 66, Opacity = 0.7 }),

        Make("violet-night", "Violet Night",
            "Milky Way over snow peaks, soft lavender accents, and a low shelf for weather and music.",
            ["dark", "lavender", "music"], "aura-dark", "#B0A2DB", "#8E7CC3", "aura-dark-obsidian-veil", "Grow", Bar(centered: true), Display,
            new AuraWidgetConfig { ShowWeather = true, WeatherX = 460, WeatherY = 614, ShowMediaPlayer = true, MediaPlayerX = 702, MediaPlayerY = 612, Opacity = 0.78 }),

        Make("lavender-cloud", "Lavender Cloud",
            "Bright sky, violet ink, and a compact block of clock, weather and battery.",
            ["light", "lavender", "airy"], "aura-lavender", "#6E5E9C", "#8E7CC3", "aura-lavender-silk", "Wave", Bar(centered: true), Display,
            new AuraWidgetConfig { ShowClock = true, ClockX = 78, ClockY = 66, ShowWeather = true, WeatherX = 266, WeatherY = 66, ShowBattery = true, BatteryX = 266, BatteryY = 198, Opacity = 0.7 }),

        Make("arctic-focus", "Arctic Focus",
            "A work desk in deep teal: focus timer and notes on the right, dock below.",
            ["dark", "cyan", "productivity"], "aura-dark", "#72B6C4", "#4EA8BE", "aura-neutral-monolith", "Outer", Dock(), Display,
            new AuraWidgetConfig { ShowFocusTimer = true, FocusTimerX = 1184, FocusTimerY = 34, ShowNotes = true, NotesX = 1184, NotesY = 234, Opacity = 0.66 }),

        Make("pacific-dawn", "Pacific Dawn",
            "Warm sand and turquoise water, muted cyan accents, and a single weather card.",
            ["light", "cyan", "warm"], "aura-light", "#3B7A87", "#4EA8BE", "aura-light-glacier-pearl", "Wipe", Bar(centered: true), Text,
            new AuraWidgetConfig { ShowWeather = true, WeatherX = 1240, WeatherY = 34, Opacity = 0.72 })
    ];

    // The number in the file name keeps the cards in this order.
    public static void Generate(string assetsRoot)
    {
        string outDir = Path.Combine(assetsRoot, "presets", "community");
        Directory.CreateDirectory(outDir);
        foreach (string old in Directory.GetFiles(outDir, "*.aurapreset")) File.Delete(old);

        for (int i = 0; i < Presets.Length; i++)
        {
            var manifest = Presets[i];
            string wallPath = Path.Combine(assetsRoot, "wallpapers", "laptop", manifest.WallpaperId + ".png");
            using var fs = new FileStream(Path.Combine(outDir, $"{i + 1:00}-{manifest.Id}.aurapreset"), FileMode.Create, FileAccess.Write, FileShare.None);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

            using (var sw = new StreamWriter(zip.CreateEntry("preset.json", CompressionLevel.Optimal).Open(), new System.Text.UTF8Encoding(false)))
            {
                sw.Write(AuraJson.Serialize(manifest));
            }
            zip.CreateEntryFromFile(wallPath, "assets/wallpaper.png", CompressionLevel.Fastest);
            using var preview = zip.CreateEntry("preview.png", CompressionLevel.Fastest).Open();
            preview.Write(Program.EncodePngBytes(RenderDesktop(manifest, wallPath)));
        }
    }

    private static AuraPresetManifest Make(string id, string name, string description, List<string> tags, string themeId, string accent, string tint,
        string wallpaperId, string transition, AuraTaskbarConfig taskbar, string font, AuraWidgetConfig widgets, bool sounds = true)
    {
        // These two are on by default; a preset shows only what it placed.
        if (widgets.ClockX == 48) widgets.ShowClock = false;
        if (widgets.StatsX == 262) widgets.ShowSystemStats = false;
        if (widgets.AnalogClockX == 48) widgets.ShowAnalogClock = false;
        widgets.Enabled = true;
        widgets.FontFamily = font;
        widgets.LayoutWidth = ScreenWidth;
        widgets.LayoutHeight = ScreenHeight;
        bool dark = themeId == "aura-dark";
        return new AuraPresetManifest
        {
            Id = id, Name = name, Author = "ZERO AURA Team", Description = description, Source = "Community", Tags = tags,
            ThemeId = themeId, AppearanceMode = dark ? "Dark" : "Light", AccentHex = accent,
            WallpaperId = wallpaperId, WallpaperTransition = transition,
            IconMode = "ZeroAura", IconTintHex = tint,
            // Light pointer on dark desktops and dark pointer on light ones, so it is always easy to see.
            CursorScheme = dark ? "W11ConceptLight" : "W11ConceptDark",
            EnableSounds = sounds, Taskbar = taskbar, FontFamily = font, Widgets = widgets,
            CreatedUtc = "2026-12-28T00:00:00Z", EmbeddedWallpaperFile = "assets/wallpaper.png"
        };
    }

    // No pins in either: applying a built-in preset keeps the user's own pinned apps.
    private static AuraTaskbarConfig Dock() => new() { Style = "FloatingDock", FloatingDockEnabled = true, PinnedApps = [] };

    private static AuraTaskbarConfig Bar(bool centered) => new()
    {
        Style = centered ? "MinimalTranslucent" : "Classic", AlignCenter = centered,
        HideSearch = true, HideTaskView = true, HideWidgets = true, PinnedApps = []
    };

    private static BitmapSource RenderDesktop(AuraPresetManifest p, string wallpaperPath)
    {
        if (Application.Current == null) _ = new Application();
        string themeFile = p.ThemeId switch { "aura-light" => "AuraLight", "aura-lavender" => "AuraLavender", _ => "AuraDark" };
        var theme = new ResourceDictionary { Source = new Uri($"pack://application:,,,/ZeroAura.UI.Shared;component/Themes/{themeFile}.xaml", UriKind.Absolute) };
        Color accent = Program.Hex(p.AccentHex);
        theme["AuraAccentColor"] = accent;
        // Shared controls inside the widgets look their colors up on the application.
        Application.Current!.Resources.MergedDictionaries.Clear();
        Application.Current.Resources.MergedDictionaries.Add(theme);
        bool dark = p.AppearanceMode == "Dark";

        var root = new Canvas { Width = ScreenWidth, Height = ScreenHeight };
        root.Children.Add(new Image { Source = new BitmapImage(new Uri(wallpaperPath)), Width = ScreenWidth, Height = ScreenHeight, Stretch = Stretch.UniformToFill });
        foreach (var (face, bounds) in AuraDesktopWidgetWindow.BuildPreviewFaces(p.Widgets, theme))
        {
            Canvas.SetLeft(face, bounds.X);
            Canvas.SetTop(face, bounds.Y);
            root.Children.Add(face);
        }

        FrameworkElement shell = p.Taskbar.FloatingDockEnabled ? AuraFloatingDockWindow.BuildShowcasePreview(dark, accent) : BuildTaskbar(p.Taskbar.AlignCenter, dark, accent);
        shell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(shell, (ScreenWidth - shell.DesiredSize.Width) / 2);
        Canvas.SetTop(shell, ScreenHeight - shell.DesiredSize.Height - (p.Taskbar.FloatingDockEnabled ? 16 : 0));
        root.Children.Add(shell);

        var size = new Size(ScreenWidth, ScreenHeight);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        const double scale = 0.625;
        var bmp = new RenderTargetBitmap((int)(ScreenWidth * scale), (int)(ScreenHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(root);
        return bmp;
    }

    /// <summary>A plain drawing of the Windows 11 taskbar, for the preview image only.</summary>
    private static Border BuildTaskbar(bool centered, bool dark, Color accent)
    {
        var ink = new SolidColorBrush(dark ? Colors.White : Color.FromRgb(0x1B, 0x1B, 0x1B));
        var icons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Left,
            Margin = new Thickness(centered ? 0 : 8, 0, 0, 0)
        };
        void Add(FrameworkElement icon, bool running)
        {
            var slot = new Grid { Width = 44, Height = 48 };
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            slot.Children.Add(icon);
            if (running) slot.Children.Add(new Border { Width = 14, Height = 3, CornerRadius = new CornerRadius(1.5), Background = new SolidColorBrush(accent), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 3) });
            icons.Children.Add(slot);
        }

        Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0H9V9H0Z M10.5,0H19.5V9H10.5Z M0,10.5H9V19.5H0Z M10.5,10.5H19.5V19.5H10.5Z"), Fill = new SolidColorBrush(Color.FromRgb(0x28, 0xA2, 0xF2)) }, false);
        foreach (string key in new[] { "explorer", "network", "settings" })
        {
            var img = new Image { Source = NativeStockIconExtractor.GetStockIcon(key), Width = 24, Height = 24 };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            Add(img, key == "explorer");
        }

        var clock = new TextBlock
        {
            Text = "10:09\n15/09/2026", FontSize = 12, FontFamily = new FontFamily(Text), Foreground = ink, TextAlignment = TextAlignment.Right,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0)
        };
        var grid = new Grid();
        grid.Children.Add(icons);
        grid.Children.Add(clock);
        return new Border
        {
            Width = ScreenWidth, Height = 48, Child = grid,
            Background = new SolidColorBrush(dark ? Color.FromArgb(0xD0, 0x1C, 0x1F, 0x26) : Color.FromArgb(0xD8, 0xF1, 0xF4, 0xF9)),
            BorderBrush = new SolidColorBrush(dark ? Color.FromArgb(0x24, 255, 255, 255) : Color.FromArgb(0x20, 0, 0, 0)),
            BorderThickness = new Thickness(0, 1, 0, 0)
        };
    }
}
