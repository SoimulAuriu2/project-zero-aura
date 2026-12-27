using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZeroAura.Core.Design;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;

namespace ZeroAura.AssetGen.Generators;

/// <summary>
/// Emits theme.json manifests for Aura Light, Aura Dark, and Aura Lavender, and renders
/// accurate 1280x720 desktop preview composites using each theme's real wallpaper and palette.
/// </summary>
internal static class ThemeManifestAndPreviewGenerator
{
    public static void Generate(string assetsRoot)
    {
        foreach (var manifest in AuraPalettes.GetBuiltInThemes())
        {
            string themeDir = Path.Combine(assetsRoot, "themes", manifest.Id);
            Directory.CreateDirectory(themeDir);

            AuraJson.WriteFile(Path.Combine(themeDir, "theme.json"), manifest);

            string wallpaperPath = Path.Combine(assetsRoot, manifest.Assets.DesktopWallpaperLaptop.Replace('/', Path.DirectorySeparatorChar));
            var previewVisual = RenderThemePreview(manifest, wallpaperPath, 1280, 720);
            Program.SavePng(Program.RenderVisual(previewVisual, 1280, 720), Path.Combine(themeDir, "preview.png"));
        }
    }

    private static DrawingVisual RenderThemePreview(AuraThemeManifest theme, string wallpaperPath, int width, int height)
    {
        var p = theme.Palette;
        bool isDark = string.Equals(theme.AppearanceMode, nameof(AuraAppearanceMode.Dark), StringComparison.OrdinalIgnoreCase);

        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();

        // 1. Real generated wallpaper backdrop
        if (File.Exists(wallpaperPath))
        {
            var wall = new BitmapImage();
            wall.BeginInit();
            wall.UriSource = new Uri(wallpaperPath, UriKind.Absolute);
            wall.DecodePixelWidth = width;
            wall.CacheOption = BitmapCacheOption.OnLoad;
            wall.EndInit();
            wall.Freeze();
            dc.DrawImage(wall, new Rect(0, 0, width, height));
        }
        else
        {
            dc.DrawRectangle(new SolidColorBrush(Program.Hex(p.Canvas)), null, new Rect(0, 0, width, height));
        }

        // 2. Miniature Personalization Center window mockup (centered, airy, refined)
        var winRect = new Rect(210, 108, 860, 480);

        // Multi-layered feathered ambient shadow
        for (int i = 1; i <= 6; i++)
        {
            double pad = i * 3.0;
            byte a = (byte)(isDark ? (18 - i * 2) : (8 - i));
            if (a <= 0) continue;
            dc.DrawRoundedRectangle(
                new SolidColorBrush(Program.HexAlpha("#000000", a)),
                null,
                new Rect(winRect.X - pad * 0.6, winRect.Y + i * 2.4, winRect.Width + pad * 1.2, winRect.Height + i * 1.2),
                14 + pad * 0.5, 14 + pad * 0.5);
        }

        // Translucent main window shell
        var winFill = new SolidColorBrush(Program.HexAlpha(p.Surface, isDark ? (byte)222 : (byte)234));
        var winBorder = new Pen(new SolidColorBrush(Program.HexAlpha(p.BorderStrong, 200)), 1.2);
        dc.DrawRoundedRectangle(winFill, winBorder, winRect, 14, 14);

        // Sidebar panel
        var sidebarRect = new Rect(winRect.X, winRect.Y, 208, winRect.Height);
        var sidebarFill = new SolidColorBrush(Program.HexAlpha(p.Sidebar, isDark ? (byte)235 : (byte)242));
        dc.PushClip(new RectangleGeometry(winRect, 14, 14));
        dc.DrawRectangle(sidebarFill, null, sidebarRect);
        dc.DrawLine(new Pen(new SolidColorBrush(Program.Hex(p.BorderHairline)), 1),
            new Point(sidebarRect.Right, winRect.Top), new Point(sidebarRect.Right, winRect.Bottom));
        dc.Pop();

        // Sidebar brand title
        var font = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var bodyFont = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Program.Hex(p.InkPrimary)), 2.2), new Point(winRect.X + 34, winRect.Y + 34), 8, 8);
        dc.DrawLine(new Pen(new SolidColorBrush(Program.Hex(p.AccentPrimary)), 2.4), new Point(winRect.X + 27, winRect.Y + 41), new Point(winRect.X + 41, winRect.Y + 27));
        DrawText(dc, "ZERO AURA", font, 12.5, p.InkPrimary, winRect.X + 52, winRect.Y + 26);

        // Sidebar nav items
        string[] navItems = ["Overview", "Themes", "Appearance", "Wallpapers", "Icons & Sounds", "Recovery"];
        for (int i = 0; i < navItems.Length; i++)
        {
            double ny = winRect.Y + 76 + i * 38;
            if (i == 1)
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(Program.Hex(p.AccentSoft)), null,
                    new Rect(winRect.X + 14, ny - 6, 180, 30), 7, 7);
            }
            DrawText(dc, navItems[i], i == 1 ? font : bodyFont, 12.5, i == 1 ? p.InkPrimary : p.InkSecondary, winRect.X + 28, ny);
        }

        // Main content area: Heading + theme swatch cards + primary CTA
        double cx = winRect.X + 244;
        double cy = winRect.Y + 38;
        DrawText(dc, theme.Name, font, 24, p.InkPrimary, cx, cy);
        DrawText(dc, theme.Tagline, bodyFont, 12.5, p.InkSecondary, cx, cy + 36);

        // Three mini palette tiles inside the window
        string[] swatchColors = [p.Canvas, p.Surface, p.AccentPrimary];
        string[] swatchNames = ["Canvas", "Surface", "Accent"];
        for (int i = 0; i < 3; i++)
        {
            var cardRect = new Rect(cx + i * 194, cy + 84, 178, 126);
            dc.DrawRoundedRectangle(new SolidColorBrush(Program.Hex(p.Elevated)),
                new Pen(new SolidColorBrush(Program.Hex(i == 2 ? p.AccentPrimary : p.BorderHairline)), i == 2 ? 1.5 : 1.0),
                cardRect, 10, 10);
            dc.DrawRoundedRectangle(new SolidColorBrush(Program.Hex(swatchColors[i])),
                new Pen(new SolidColorBrush(Program.Hex(p.BorderHairline)), 1),
                new Rect(cardRect.X + 12, cardRect.Y + 12, cardRect.Width - 24, 68), 7, 7);
            DrawText(dc, swatchNames[i], font, 12, p.InkPrimary, cardRect.X + 14, cardRect.Y + 90);
            DrawText(dc, swatchColors[i], bodyFont, 11, p.InkMuted, cardRect.X + 14, cardRect.Y + 106);
        }

        // Bottom info strip + CTA (clean breathing room, zero overlap)
        var stripRect = new Rect(cx, cy + 236, 566, 94);
        dc.DrawRoundedRectangle(new SolidColorBrush(Program.Hex(p.Elevated)),
            new Pen(new SolidColorBrush(Program.Hex(p.BorderHairline)), 1), stripRect, 10, 10);
        DrawText(dc, "Cohesive Personalization", font, 14, p.InkPrimary, stripRect.X + 22, stripRect.Y + 21);
        DrawText(dc, "4K wallpapers · 34 icons · Original sounds · Rollback ready", bodyFont, 12, p.InkSecondary, stripRect.X + 22, stripRect.Y + 47);

        var ctaRect = new Rect(stripRect.Right - 146, stripRect.Y + 28, 124, 38);
        dc.DrawRoundedRectangle(new SolidColorBrush(Program.Hex(p.AccentPrimary)), null, ctaRect, 8, 8);
        DrawCenteredText(dc, "Apply theme", font, 12.5, p.OnAccentInk, ctaRect);

        // Status pills (centered labels)
        string[] pills = ["Win11 Safe", "Defender Intact", "Rollback Ready"];
        for (int i = 0; i < pills.Length; i++)
        {
            var pr = new Rect(cx + i * 124, cy + 356, 112, 28);
            dc.DrawRoundedRectangle(new SolidColorBrush(Program.Hex(p.AccentSoft)), null, pr, 14, 14);
            DrawCenteredText(dc, pills[i], bodyFont, 11, p.InkPrimary, pr);
        }

        // 3. Minimalist centered floating translucent taskbar mockup (exact horizontal symmetry)
        var tbRect = new Rect(width / 2.0 - 168, height - 66, 336, 48);
        dc.DrawRoundedRectangle(new SolidColorBrush(Program.HexAlpha(p.Surface, isDark ? (byte)205 : (byte)222)),
            new Pen(new SolidColorBrush(Program.HexAlpha(p.BorderStrong, 150)), 1), tbRect, 14, 14);

        string[] dockColors = [p.AccentPrimary, "#7DA7D9", "#9B8CC4", "#72B6C4", p.InkMuted];
        double iconSize = 26;
        double gap = 22;
        double totalRowWidth = dockColors.Length * iconSize + (dockColors.Length - 1) * gap;
        double startX = tbRect.X + (tbRect.Width - totalRowWidth) / 2.0;
        double iconY = tbRect.Y + (tbRect.Height - iconSize) / 2.0;
        for (int i = 0; i < dockColors.Length; i++)
        {
            var iconRect = new Rect(startX + i * (iconSize + gap), iconY, iconSize, iconSize);
            dc.DrawRoundedRectangle(new SolidColorBrush(Program.HexAlpha(dockColors[i], isDark ? (byte)215 : (byte)200)), null, iconRect, 7, 7);
        }

        return visual;
    }

    private static void DrawText(DrawingContext dc, string text, Typeface typeface, double size, string colorHex, double x, double y)
    {
        var ft = new FormattedText(
            text,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            size,
            new SolidColorBrush(Program.Hex(colorHex)),
            1.0);
        dc.DrawText(ft, new Point(x, y));
    }

    private static void DrawCenteredText(DrawingContext dc, string text, Typeface typeface, double size, string colorHex, Rect bounds)
    {
        var ft = new FormattedText(
            text,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            size,
            new SolidColorBrush(Program.Hex(colorHex)),
            1.0);
        dc.DrawText(ft, new Point(bounds.X + (bounds.Width - ft.Width) / 2.0, bounds.Y + (bounds.Height - ft.Height) / 2.0));
    }
}
