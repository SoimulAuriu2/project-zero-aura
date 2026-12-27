using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;

namespace ZeroAura.AssetGen.Generators;

/// <summary>
/// Generates 34 sculpted, silhouette-driven Brushed Anodized Metal and Frosted Chalk icons
/// across 7 resolutions (16..256 px) plus SVG stubs. Engineered specifically for Project Zero-style
/// live HSL metallic tinting: metallic bodies sit in mid-luminance while chalk-white glyphs
/// stay pure white (L >= 0.94) so tinting shifts the anodized finish cleanly without muddying glyphs.
/// </summary>
internal static class IconPackGenerator
{
    private static readonly int[] Sizes = [16, 24, 32, 48, 64, 128, 256];

    private sealed record IconSpec(string Key, string Category, string Description, string BodyTop, string BodyBottom, string RimHex, string GlyphKind);

    private static readonly IconSpec[] Specs =
    [
        // Shell (distinct physical silhouettes, zero square tiles!)
        new("this-pc", "Shell", "Computer and system overview", "#6C93C2", "#354F70", "#A6CBF2", "monitor"),
        new("user-folder", "Shell", "Personal user profile folder", "#6A91BF", "#344E6E", "#A4C9F0", "user"),
        new("network", "Shell", "Network and connected devices", "#52A2B5", "#2B5968", "#94D4E2", "globe"),
        new("recycle-empty", "Shell", "Empty Recycle Bin", "#7E93AB", "#425264", "#BCCCE0", "trash-empty"),
        new("recycle-full", "Shell", "Recycle Bin with items", "#6A94C4", "#325175", "#A6CBF2", "trash-full"),
        new("control-panel", "Shell", "Classic Control Panel", "#6D8BA8", "#394D63", "#A9C2DA", "sliders"),
        new("settings", "Shell", "System Settings", "#668AB2", "#324964", "#A4C4E6", "gear"),
        new("home", "Shell", "File Explorer Home", "#6690BF", "#324E6E", "#A2C8F0", "home"),
        new("gallery", "Shell", "Photos and Gallery", "#8C78BD", "#4B3F70", "#C5B8EA", "gallery"),
        new("explorer", "Shell", "File Explorer", "#648FBF", "#314C6D", "#A0C7F0", "explorer"),
        new("printer", "Shell", "Printers and scanners", "#7A8FA6", "#3E4E61", "#B6C7DA", "printer"),
        new("shortcut-overlay", "Overlay", "Minimal shortcut arrow overlay", "#6D98C8", "#335478", "#B2D2F5", "shortcut"),
        new("uac-shield", "Overlay", "Subtle elevation shield", "#5B8DC4", "#2B4D75", "#9EC8F5", "shield"),

        // Folders (layered sculpted anodized aluminum folders + pure chalk glyphs)
        new("folder", "Folder", "Standard folder", "#6690BE", "#314E70", "#A4CAF2", "none"),
        new("folder-open", "Folder", "Open folder", "#6A96C6", "#314E70", "#A9CEF5", "open"),
        new("folder-desktop", "Folder", "Desktop folder", "#638EBD", "#2F4C6E", "#A0C7F0", "desktop"),
        new("folder-documents", "Folder", "Documents folder", "#6690BE", "#314E70", "#A4CAF2", "doc"),
        new("folder-downloads", "Folder", "Downloads folder", "#4EA0B4", "#265968", "#91D2E2", "download"),
        new("folder-pictures", "Folder", "Pictures folder", "#8976BA", "#483C6E", "#C2B5E8", "image"),
        new("folder-music", "Folder", "Music folder", "#6B82C4", "#374675", "#AABDF0", "music"),
        new("folder-videos", "Folder", "Videos folder", "#8B74BC", "#4B3A70", "#C5B4EA", "video"),
        new("folder-favorites", "Folder", "Favorites folder", "#C4A255", "#735A24", "#EBD08A", "star"),

        // Drives (sleek horizontal brushed aluminum SSD/drive chassis)
        new("drive-os", "Drive", "Operating system drive (C:)", "#6892C2", "#314B6B", "#A6CBF2", "drive-os"),
        new("drive-fixed", "Drive", "Internal fixed disk", "#7A8FA8", "#3B4A5E", "#B6C7DC", "drive-fixed"),
        new("drive-usb", "Drive", "Removable USB drive", "#4DA0B4", "#245766", "#90D2E2", "drive-usb"),
        new("drive-network", "Drive", "Mapped network drive", "#638FC0", "#2F4C6E", "#A0C8F2", "drive-net"),

        // Files (bright folded-corner chalk parchment sheet + anodized header band + bold glyph)
        new("file-generic", "File", "Generic file", "#6E8299", "#3E4E61", "#A8B8CC", "file-none"),
        new("file-text", "File", "Plain text and markdown", "#5A89B8", "#335478", "#9EC4EA", "file-text"),
        new("file-code", "File", "Source code and scripts", "#4496A8", "#235866", "#8CCDD9", "file-code"),
        new("file-image", "File", "Image file", "#836FB5", "#4B3C70", "#BDB0E3", "file-image"),
        new("file-audio", "File", "Audio file", "#5E79BD", "#35497A", "#A2B7ED", "file-audio"),
        new("file-video", "File", "Video file", "#876FB8", "#4D3B73", "#C2B0E8", "file-video"),
        new("file-archive", "File", "Compressed archive", "#B38E52", "#6E5426", "#DFC18A", "file-archive"),
        new("file-pdf", "File", "PDF document", "#BE6475", "#783542", "#E8A6B2", "file-pdf")
    ];

    private static Color ChalkWhite => Color.FromRgb(0xF8, 0xFB, 0xFE); // L ~= 0.98 (protected during tint)
    private static Brush ChalkBrush => Freeze(new SolidColorBrush(ChalkWhite));

    public static void Generate(string assetsRoot)
    {
        string icoDir = Path.Combine(assetsRoot, "icons", "aura-default");
        string svgDir = Path.Combine(assetsRoot, "icons", "svg");
        Directory.CreateDirectory(icoDir);
        Directory.CreateDirectory(svgDir);

        var manifest = new IconPackManifest
        {
            SchemaVersion = "1.0",
            Id = "aura-default",
            Name = "ZERO AURA Anodized Icons",
            Version = "2.0.0",
            Sizes = [.. Sizes]
        };

        foreach (var spec in Specs)
        {
            var frames = new List<(int Size, byte[] PngBytes)>();
            foreach (int size in Sizes)
            {
                var visual = DrawIcon(spec, size);
                var bmp = Program.RenderVisual(visual, size, size);
                frames.Add((size, Program.EncodePngBytes(bmp)));
            }

            IcoWriter.Write(Path.Combine(icoDir, $"{spec.Key}.ico"), frames);
            File.WriteAllText(Path.Combine(svgDir, $"{spec.Key}.svg"), BuildSvgStub(spec), new UTF8Encoding(false));

            manifest.Icons.Add(new IconEntry
            {
                Key = spec.Key,
                FileName = $"{spec.Key}.ico",
                Category = spec.Category,
                Description = spec.Description
            });
        }

        AuraJson.WriteFile(Path.Combine(assetsRoot, "icons", "icons.json"), manifest);
    }

    private static DrawingVisual DrawIcon(IconSpec spec, int size)
    {
        var visual = new DrawingVisual();
        double s = size / 256.0;
        using var dc = visual.RenderOpen();

        switch (spec.Category)
        {
            case "Folder":
                DrawFolder(dc, s, spec);
                break;
            case "Drive":
                DrawDrive(dc, s, spec);
                break;
            case "File":
                DrawFile(dc, s, spec);
                break;
            case "Overlay":
                if (spec.Key == "shortcut-overlay") DrawShortcutOverlay(dc, s, spec);
                else DrawShield(dc, s, spec);
                break;
            default:
                DrawShellObject(dc, s, spec);
                break;
        }

        return visual;
    }

    private static void DrawFolder(DrawingContext dc, double s, IconSpec spec)
    {
        // Soft ambient drop shadow
        dc.DrawRoundedRectangle(ShadowBrush(76), null, R(22, 204, 212, 26, s), 13 * s, 13 * s);

        // Rear folder tab plate (slightly darker anodized tone)
        var backGeo = new PathGeometry();
        var fig = new PathFigure { StartPoint = P(24, 62, s), IsClosed = true };
        fig.Segments.Add(new ArcSegment(P(42, 44, s), S(18, 18, s), 0, false, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(P(96, 44, s), true));
        fig.Segments.Add(new BezierSegment(P(110, 44, s), P(116, 62, s), P(128, 62, s), true));
        fig.Segments.Add(new LineSegment(P(214, 62, s), true));
        fig.Segments.Add(new ArcSegment(P(232, 80, s), S(18, 18, s), 0, false, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(P(232, 198, s), true));
        fig.Segments.Add(new ArcSegment(P(214, 216, s), S(18, 18, s), 0, false, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(P(42, 216, s), true));
        fig.Segments.Add(new ArcSegment(P(24, 198, s), S(18, 18, s), 0, false, SweepDirection.Clockwise, true));
        backGeo.Figures.Add(fig);
        backGeo.Freeze();

        var backBrush = Freeze(new LinearGradientBrush(
            Darken(spec.BodyTop, 0.22), Darken(spec.BodyBottom, 0.16), new Point(0, 0), new Point(0, 1)));
        dc.DrawGeometry(backBrush, null, backGeo);

        // Crisp chalk inner paper peeking out of folder lip
        double paperTop = spec.GlyphKind == "open" ? 58 : 74;
        dc.DrawRoundedRectangle(ChalkBrush, null, R(40, paperTop, 176, 56, s), 8 * s, 8 * s);

        // Front anodized metallic leaf
        double frontTop = spec.GlyphKind == "open" ? 96 : 84;
        var frontRect = R(24, frontTop, 208, 216 - frontTop, s);
        var frontBrush = Freeze(new LinearGradientBrush(
            Program.Hex(spec.BodyTop), Program.Hex(spec.BodyBottom), new Point(0.15, 0), new Point(0.85, 1)));
        var rimPen = Freeze(new Pen(new SolidColorBrush(Program.HexAlpha(spec.RimHex, 200)), Math.Max(1.0, 2.2 * s)));
        dc.DrawRoundedRectangle(frontBrush, rimPen, frontRect, 18 * s, 18 * s);

        // Top specular bevel strip inside front leaf
        var bevel = Freeze(new LinearGradientBrush(
            Color.FromArgb(88, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), new Point(0, 0), new Point(0, 1)));
        dc.DrawRoundedRectangle(bevel, null, R(28, frontTop + 2, 200, 24, s), 14 * s, 14 * s);

        // Subtle horizontal crease groove
        var groovePen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(42, 12, 18, 28)), Math.Max(1.0, 1.8 * s)));
        dc.DrawLine(groovePen, P(36, 196, s), P(220, 196, s));

        // Pure chalk-white center badge glyph
        double cy = frontTop + (216 - frontTop) * 0.49;
        DrawFolderGlyph(dc, s, spec.GlyphKind, 128, cy);
    }

    private static void DrawFolderGlyph(DrawingContext dc, double s, string kind, double cx, double cy)
    {
        var pen = RoundPen(ChalkWhite, Math.Max(1.8, 7.5 * s));
        switch (kind)
        {
            case "desktop":
                dc.DrawRoundedRectangle(null, pen, R(cx - 28, cy - 20, 56, 36, s), 6 * s, 6 * s);
                dc.DrawLine(pen, P(cx, cy + 16, s), P(cx, cy + 25, s));
                dc.DrawLine(pen, P(cx - 16, cy + 25, s), P(cx + 16, cy + 25, s));
                break;
            case "doc":
                dc.DrawRoundedRectangle(null, pen, R(cx - 22, cy - 26, 44, 52, s), 6 * s, 6 * s);
                dc.DrawLine(pen, P(cx - 11, cy - 8, s), P(cx + 11, cy - 8, s));
                dc.DrawLine(pen, P(cx - 11, cy + 5, s), P(cx + 11, cy + 5, s));
                dc.DrawLine(pen, P(cx - 11, cy + 17, s), P(cx + 3, cy + 17, s));
                break;
            case "download":
                dc.DrawLine(pen, P(cx, cy - 24, s), P(cx, cy + 12, s));
                DrawPolyline(dc, pen, [P(cx - 17, cy - 3, s), P(cx, cy + 14, s), P(cx + 17, cy - 3, s)]);
                dc.DrawLine(pen, P(cx - 22, cy + 24, s), P(cx + 22, cy + 24, s));
                break;
            case "image":
                dc.DrawRoundedRectangle(null, pen, R(cx - 26, cy - 22, 52, 44, s), 6 * s, 6 * s);
                dc.DrawEllipse(ChalkBrush, null, P(cx - 10, cy - 8, s), 5.5 * s, 5.5 * s);
                DrawPolyline(dc, pen, [P(cx - 20, cy + 14, s), P(cx - 4, cy - 2, s), P(cx + 8, cy + 10, s), P(cx + 15, cy + 3, s), P(cx + 22, cy + 12, s)]);
                break;
            case "music":
                dc.DrawEllipse(ChalkBrush, null, P(cx - 14, cy + 18, s), 9.5 * s, 7.5 * s);
                dc.DrawEllipse(ChalkBrush, null, P(cx + 14, cy + 12, s), 9.5 * s, 7.5 * s);
                dc.DrawLine(pen, P(cx - 5.5, cy + 16, s), P(cx - 5.5, cy - 18, s));
                dc.DrawLine(pen, P(cx + 22.5, cy + 10, s), P(cx + 22.5, cy - 24, s));
                dc.DrawLine(RoundPen(ChalkWhite, Math.Max(2.2, 8.5 * s)), P(cx - 5.5, cy - 18, s), P(cx + 22.5, cy - 24, s));
                break;
            case "video":
                dc.DrawGeometry(ChalkBrush, null, MakePoly([P(cx - 16, cy - 22, s), P(cx + 22, cy, s), P(cx - 16, cy + 22, s)]));
                break;
            case "star":
                var pts = new Point[10];
                for (int i = 0; i < 10; i++)
                {
                    double a = -Math.PI / 2 + i * Math.PI / 5;
                    double rad = (i % 2 == 0 ? 26 : 11.5) * s;
                    pts[i] = new Point(cx + Math.Cos(a) * rad, cy + Math.Sin(a) * rad);
                }
                dc.DrawGeometry(ChalkBrush, null, MakePoly(pts));
                break;
        }
    }

    private static void DrawDrive(DrawingContext dc, double s, IconSpec spec)
    {
        dc.DrawRoundedRectangle(ShadowBrush(80), null, R(22, 188, 212, 24, s), 12 * s, 12 * s);

        // Top slanted aluminum deck (3D perspective silhouette)
        var topDeck = MakePoly([P(46, 86, s), P(210, 86, s), P(234, 128, s), P(22, 128, s)]);
        var topBrush = Freeze(new LinearGradientBrush(
            Lighten(spec.BodyTop, 0.14), Program.Hex(spec.BodyTop), new Point(0, 0), new Point(0, 1)));
        dc.DrawGeometry(topBrush, Freeze(new Pen(new SolidColorBrush(Program.HexAlpha(spec.RimHex, 190)), Math.Max(1.0, 2.0 * s))), topDeck);

        // Front machined chassis face
        var faceBrush = Freeze(new LinearGradientBrush(
            Darken(spec.BodyTop, 0.08), Program.Hex(spec.BodyBottom), new Point(0, 0), new Point(0, 1)));
        dc.DrawRoundedRectangle(faceBrush, Freeze(new Pen(new SolidColorBrush(Program.HexAlpha(spec.RimHex, 180)), Math.Max(1.0, 2.0 * s))),
            R(22, 124, 212, 74, s), 14 * s, 14 * s);

        // Recessed dark drive bay slot
        dc.DrawRoundedRectangle(Freeze(new SolidColorBrush(Color.FromArgb(140, 10, 14, 22))), null,
            R(40, 148, 132, 24, s), 8 * s, 8 * s);

        // Clean chalk status LED pip + capacity strip
        dc.DrawRoundedRectangle(ChalkBrush, null, R(50, 156, 72, 8, s), 4 * s, 4 * s);
        dc.DrawEllipse(ChalkBrush, null, P(200, 160, s), 8.5 * s, 8.5 * s);

        // Subtle engraved top-deck role glyph
        var pen = RoundPen(ChalkWhite, Math.Max(1.6, 5.5 * s));
        if (spec.GlyphKind == "drive-os")
        {
            dc.DrawEllipse(null, pen, P(128, 106, s), 12 * s, 8 * s);
            dc.DrawLine(pen, P(118, 111, s), P(138, 101, s));
        }
        else if (spec.GlyphKind == "drive-usb")
        {
            dc.DrawLine(pen, P(128, 96, s), P(128, 116, s));
            dc.DrawLine(pen, P(128, 108, s), P(112, 102, s));
            dc.DrawLine(pen, P(128, 108, s), P(144, 102, s));
            dc.DrawEllipse(ChalkBrush, null, P(128, 95, s), 4 * s, 4 * s);
        }
        else if (spec.GlyphKind == "drive-net")
        {
            dc.DrawLine(pen, P(88, 106, s), P(168, 106, s));
            dc.DrawEllipse(ChalkBrush, null, P(128, 106, s), 5.5 * s, 5.5 * s);
        }
    }

    private static void DrawFile(DrawingContext dc, double s, IconSpec spec)
    {
        dc.DrawRoundedRectangle(ShadowBrush(68), null, R(48, 222, 160, 18, s), 9 * s, 9 * s);

        // Bright folded-corner chalk parchment sheet (stays crisp & bright during tinting)
        var pageGeo = new PathGeometry();
        var fig = new PathFigure { StartPoint = P(50, 44, s), IsClosed = true };
        fig.Segments.Add(new ArcSegment(P(68, 26, s), S(18, 18, s), 0, false, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(P(156, 26, s), true));
        fig.Segments.Add(new LineSegment(P(208, 78, s), true));
        fig.Segments.Add(new LineSegment(P(208, 212, s), true));
        fig.Segments.Add(new ArcSegment(P(190, 230, s), S(18, 18, s), 0, false, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(P(68, 230, s), true));
        fig.Segments.Add(new ArcSegment(P(50, 212, s), S(18, 18, s), 0, false, SweepDirection.Clockwise, true));
        pageGeo.Figures.Add(fig);
        pageGeo.Freeze();

        var pageBrush = Freeze(new LinearGradientBrush(
            Color.FromRgb(0xFC, 0xFD, 0xFF), Color.FromRgb(0xF1, 0xF4, 0xF8), new Point(0, 0), new Point(0, 1)));
        var borderPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(95, 68, 82, 102)), Math.Max(1.0, 2.2 * s)));
        dc.DrawGeometry(pageBrush, borderPen, pageGeo);

        // Anodized colored top band (recolors live!)
        var bandBrush = Freeze(new LinearGradientBrush(
            Program.Hex(spec.BodyTop), Program.Hex(spec.BodyBottom), new Point(0, 0), new Point(1, 1)));
        dc.DrawRoundedRectangle(bandBrush, null, R(50, 26, 106, 26, s), 8 * s, 8 * s);
        dc.DrawRectangle(bandBrush, null, R(50, 42, 158, 12, s));

        // Folded corner flap
        var flap = MakePoly([P(156, 26, s), P(156, 78, s), P(208, 78, s)]);
        dc.DrawGeometry(Freeze(new SolidColorBrush(Program.HexAlpha(spec.RimHex, 185))), null, flap);

        // Bold center badge icon tinted in anodized body tone
        var badgeBrush = Freeze(new LinearGradientBrush(
            Program.Hex(spec.BodyTop), Program.Hex(spec.BodyBottom), new Point(0, 0), new Point(0, 1)));
        var glyphPen = RoundPen(Program.Hex(spec.BodyTop), Math.Max(2.0, 8.5 * s));

        switch (spec.GlyphKind)
        {
            case "file-text":
            case "file-none":
                dc.DrawLine(glyphPen, P(80, 106, s), P(174, 106, s));
                dc.DrawLine(glyphPen, P(80, 134, s), P(174, 134, s));
                dc.DrawLine(glyphPen, P(80, 162, s), P(174, 162, s));
                dc.DrawLine(glyphPen, P(80, 190, s), P(138, 190, s));
                break;
            case "file-code":
                DrawPolyline(dc, glyphPen, [P(104, 114, s), P(74, 146, s), P(104, 178, s)]);
                DrawPolyline(dc, glyphPen, [P(154, 114, s), P(184, 146, s), P(154, 178, s)]);
                dc.DrawLine(glyphPen, P(138, 106, s), P(120, 186, s));
                break;
            case "file-image":
                dc.DrawRoundedRectangle(badgeBrush, null, R(74, 104, 110, 84, s), 12 * s, 12 * s);
                dc.DrawEllipse(ChalkBrush, null, P(104, 130, s), 10 * s, 10 * s);
                DrawPolyline(dc, RoundPen(ChalkWhite, Math.Max(1.8, 7.0 * s)),
                    [P(88, 172, s), P(118, 144, s), P(138, 164, s), P(154, 148, s), P(172, 168, s)]);
                break;
            case "file-audio":
                dc.DrawRoundedRectangle(badgeBrush, null, R(74, 100, 110, 92, s), 14 * s, 14 * s);
                var notePen = RoundPen(ChalkWhite, Math.Max(1.8, 7.0 * s));
                dc.DrawEllipse(ChalkBrush, null, P(110, 168, s), 10 * s, 8 * s);
                dc.DrawEllipse(ChalkBrush, null, P(144, 160, s), 10 * s, 8 * s);
                dc.DrawLine(notePen, P(118, 166, s), P(118, 124, s));
                dc.DrawLine(notePen, P(152, 158, s), P(152, 118, s));
                dc.DrawLine(RoundPen(ChalkWhite, Math.Max(2.4, 8.5 * s)), P(118, 124, s), P(152, 118, s));
                break;
            case "file-video":
                dc.DrawRoundedRectangle(badgeBrush, null, R(74, 104, 110, 84, s), 14 * s, 14 * s);
                dc.DrawGeometry(ChalkBrush, null, MakePoly([P(114, 124, s), P(156, 146, s), P(114, 168, s)]));
                break;
            case "file-archive":
                for (int i = 0; i < 6; i++)
                {
                    double x = (i % 2 == 0) ? 116 : 128;
                    dc.DrawRoundedRectangle(badgeBrush, null, R(x, 82 + i * 18, 16, 11, s), 3 * s, 3 * s);
                }
                dc.DrawRoundedRectangle(badgeBrush, null, R(108, 188, 42, 22, s), 6 * s, 6 * s);
                break;
            case "file-pdf":
                dc.DrawRoundedRectangle(badgeBrush, null, R(70, 124, 118, 52, s), 10 * s, 10 * s);
                var ft = new FormattedText("PDF", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    34 * s, ChalkBrush, 1.0);
                dc.DrawText(ft, new Point(129 * s - ft.Width / 2, 150 * s - ft.Height / 2));
                break;
        }
    }

    private static void DrawShellObject(DrawingContext dc, double s, IconSpec spec)
    {
        var bodyGrad = Freeze(new LinearGradientBrush(
            Program.Hex(spec.BodyTop), Program.Hex(spec.BodyBottom), new Point(0.15, 0), new Point(0.85, 1)));
        var rimPen = Freeze(new Pen(new SolidColorBrush(Program.HexAlpha(spec.RimHex, 210)), Math.Max(1.0, 2.6 * s)));

        switch (spec.GlyphKind)
        {
            case "monitor": // Frameless studio display on sculpted aluminum stand
                dc.DrawRoundedRectangle(ShadowBrush(76), null, R(72, 214, 112, 18, s), 9 * s, 9 * s);
                // Sculpted stand neck + base
                dc.DrawRectangle(Freeze(new SolidColorBrush(Darken(spec.BodyTop, 0.10))), null, R(112, 174, 32, 34, s));
                dc.DrawRoundedRectangle(bodyGrad, rimPen, R(74, 204, 108, 18, s), 9 * s, 9 * s);
                // Display bezel + inner anodized screen
                dc.DrawRoundedRectangle(bodyGrad, rimPen, R(22, 38, 212, 142, s), 18 * s, 18 * s);
                dc.DrawRoundedRectangle(Freeze(new LinearGradientBrush(Darken(spec.BodyBottom, 0.18), Program.Hex(spec.BodyBottom), new Point(0, 0), new Point(1, 1))),
                    null, R(34, 50, 188, 118, s), 10 * s, 10 * s);
                // Diagonal soft glass sheen
                dc.DrawGeometry(Freeze(new SolidColorBrush(Color.FromArgb(46, 255, 255, 255))), null,
                    MakePoly([P(34, 50, s), P(140, 50, s), P(78, 168, s), P(34, 168, s)]));
                dc.DrawEllipse(ChalkBrush, null, P(128, 109, s), 20 * s, 20 * s);
                dc.DrawLine(RoundPen(Program.Hex(spec.BodyBottom), Math.Max(1.6, 5 * s)), P(118, 119, s), P(138, 99, s));
                break;

            case "user": // Brushed medallion + pure chalk silhouette
                dc.DrawEllipse(ShadowBrush(76), null, P(128, 224, s), 72 * s, 12 * s);
                dc.DrawEllipse(bodyGrad, rimPen, P(128, 128, s), 100 * s, 100 * s);
                dc.DrawEllipse(ChalkBrush, null, P(128, 98, s), 30 * s, 30 * s);
                var sh = new PathGeometry();
                var sf = new PathFigure { StartPoint = P(72, 182, s), IsClosed = true };
                sf.Segments.Add(new BezierSegment(P(72, 138, s), P(184, 138, s), P(184, 182, s), true));
                sf.Segments.Add(new BezierSegment(P(162, 202, s), P(94, 202, s), P(72, 182, s), true));
                sh.Figures.Add(sf);
                sh.Freeze();
                dc.DrawGeometry(ChalkBrush, null, sh);
                break;

            case "globe": // Sculpted sphere with chalk meridians
                dc.DrawEllipse(ShadowBrush(72), null, P(128, 224, s), 68 * s, 12 * s);
                dc.DrawEllipse(bodyGrad, rimPen, P(128, 126, s), 98 * s, 98 * s);
                var gp = RoundPen(ChalkWhite, Math.Max(1.6, 6.5 * s));
                dc.DrawEllipse(null, gp, P(128, 126, s), 44 * s, 92 * s);
                dc.DrawLine(gp, P(36, 126, s), P(220, 126, s));
                dc.DrawLine(gp, P(52, 86, s), P(204, 86, s));
                dc.DrawLine(gp, P(52, 166, s), P(204, 166, s));
                break;

            case "trash-empty":
            case "trash-full": // Tapered frosted ribbed bin (+ crisp sheets when full)
                dc.DrawEllipse(ShadowBrush(76), null, P(128, 224, s), 64 * s, 11 * s);
                if (spec.GlyphKind == "trash-full")
                {
                    dc.PushTransform(new RotateTransform(-14, 108 * s, 72 * s));
                    dc.DrawRoundedRectangle(ChalkBrush, null, R(74, 30, 56, 72, s), 6 * s, 6 * s);
                    dc.Pop();
                    dc.PushTransform(new RotateTransform(16, 146 * s, 76 * s));
                    dc.DrawRoundedRectangle(Freeze(new SolidColorBrush(Color.FromRgb(0xEA, 0xF0, 0xF7))), null, R(122, 34, 56, 70, s), 6 * s, 6 * s);
                    dc.Pop();
                }
                var binGeo = MakePoly([P(56, 76, s), P(200, 76, s), P(182, 218, s), P(74, 218, s)]);
                dc.DrawGeometry(bodyGrad, rimPen, binGeo);
                // Rim lip
                dc.DrawRoundedRectangle(Freeze(new SolidColorBrush(Program.Hex(spec.RimHex))), null, R(46, 62, 164, 22, s), 10 * s, 10 * s);
                var rp = RoundPen(ChalkWhite, Math.Max(1.6, 7 * s));
                dc.DrawLine(rp, P(100, 108, s), P(106, 192, s));
                dc.DrawLine(rp, P(128, 108, s), P(128, 194, s));
                dc.DrawLine(rp, P(156, 108, s), P(150, 192, s));
                break;

            case "sliders": // Machined anodized panel with 3 crisp chalk tracks & knobs
                dc.DrawRoundedRectangle(ShadowBrush(70), null, R(38, 212, 180, 18, s), 9 * s, 9 * s);
                dc.DrawRoundedRectangle(bodyGrad, rimPen, R(30, 42, 196, 174, s), 28 * s, 28 * s);
                var sp = RoundPen(ChalkWhite, Math.Max(1.8, 9 * s));
                dc.DrawLine(sp, P(66, 86, s), P(190, 86, s));
                dc.DrawLine(sp, P(66, 129, s), P(190, 129, s));
                dc.DrawLine(sp, P(66, 172, s), P(190, 172, s));
                dc.DrawEllipse(ChalkBrush, null, P(102, 86, s), 14 * s, 14 * s);
                dc.DrawEllipse(ChalkBrush, null, P(156, 129, s), 14 * s, 14 * s);
                dc.DrawEllipse(ChalkBrush, null, P(112, 172, s), 14 * s, 14 * s);
                break;

            case "gear": // Precision 8-tooth machined anodized gear silhouette
                dc.DrawEllipse(ShadowBrush(72), null, P(128, 224, s), 70 * s, 11 * s);
                var gearPts = new List<Point>();
                const int teeth = 8;
                for (int i = 0; i < teeth * 4; i++)
                {
                    double a = i * (2 * Math.PI / (teeth * 4));
                    bool outer = (i % 4 == 1 || i % 4 == 2);
                    double rad = (outer ? 98 : 76) * s;
                    gearPts.Add(new Point(128 * s + Math.Cos(a) * rad, 126 * s + Math.Sin(a) * rad));
                }
                dc.DrawGeometry(bodyGrad, rimPen, MakePoly([.. gearPts]));
                dc.DrawEllipse(Freeze(new SolidColorBrush(Darken(spec.BodyBottom, 0.25))), null, P(128, 126, s), 42 * s, 42 * s);
                dc.DrawEllipse(ChalkBrush, null, P(128, 126, s), 28 * s, 28 * s);
                break;

            case "home": // Sculpted house silhouette
                dc.DrawRoundedRectangle(ShadowBrush(68), null, R(48, 214, 160, 18, s), 9 * s, 9 * s);
                var roof = MakePoly([P(26, 122, s), P(128, 34, s), P(230, 122, s)]);
                var house = MakePoly([P(52, 112, s), P(204, 112, s), P(204, 214, s), P(52, 214, s)]);
                dc.DrawGeometry(bodyGrad, rimPen, house);
                dc.DrawGeometry(Freeze(new LinearGradientBrush(Lighten(spec.BodyTop, 0.14), Program.Hex(spec.BodyTop), new Point(0, 0), new Point(0, 1))), rimPen, roof);
                dc.DrawRoundedRectangle(ChalkBrush, null, R(106, 150, 44, 64, s), 10 * s, 10 * s);
                break;

            case "gallery": // Layered tilted photo cards
                dc.PushTransform(new RotateTransform(-8, 112 * s, 128 * s));
                dc.DrawRoundedRectangle(Freeze(new SolidColorBrush(Darken(spec.BodyTop, 0.12))), null, R(38, 46, 156, 146, s), 18 * s, 18 * s);
                dc.Pop();
                dc.DrawRoundedRectangle(bodyGrad, rimPen, R(52, 60, 166, 148, s), 20 * s, 20 * s);
                dc.DrawEllipse(ChalkBrush, null, P(104, 108, s), 16 * s, 16 * s);
                DrawPolyline(dc, RoundPen(ChalkWhite, Math.Max(2.0, 9 * s)), [P(72, 180, s), P(116, 134, s), P(146, 164, s), P(168, 144, s), P(198, 178, s)]);
                break;

            case "explorer": // Sculpted dual-pane Explorer folder-window
                dc.DrawRoundedRectangle(ShadowBrush(74), null, R(30, 210, 196, 18, s), 9 * s, 9 * s);
                dc.DrawRoundedRectangle(bodyGrad, rimPen, R(24, 48, 208, 164, s), 20 * s, 20 * s);
                dc.DrawRoundedRectangle(Freeze(new SolidColorBrush(Color.FromArgb(145, 255, 255, 255))), null, R(40, 88, 176, 108, s), 10 * s, 10 * s);
                dc.DrawEllipse(ChalkBrush, null, P(52, 68, s), 7 * s, 7 * s);
                dc.DrawEllipse(ChalkBrush, null, P(74, 68, s), 7 * s, 7 * s);
                dc.DrawRoundedRectangle(Freeze(new SolidColorBrush(Program.Hex(spec.BodyTop))), null, R(56, 106, 44, 72, s), 6 * s, 6 * s);
                dc.DrawRoundedRectangle(Freeze(new SolidColorBrush(Program.Hex(spec.BodyBottom))), null, R(112, 106, 88, 30, s), 6 * s, 6 * s);
                dc.DrawRoundedRectangle(Freeze(new SolidColorBrush(Program.Hex(spec.BodyBottom))), null, R(112, 148, 88, 30, s), 6 * s, 6 * s);
                break;

            case "printer": // Modern desktop printer silhouette with emerging chalk page
                dc.DrawRoundedRectangle(ShadowBrush(72), null, R(34, 210, 188, 18, s), 9 * s, 9 * s);
                dc.DrawRoundedRectangle(ChalkBrush, null, R(74, 34, 108, 56, s), 8 * s, 8 * s);
                dc.DrawRoundedRectangle(bodyGrad, rimPen, R(26, 84, 204, 96, s), 18 * s, 18 * s);
                dc.DrawRoundedRectangle(ChalkBrush, null, R(72, 148, 112, 74, s), 8 * s, 8 * s);
                dc.DrawEllipse(ChalkBrush, null, P(198, 110, s), 8 * s, 8 * s);
                dc.DrawLine(RoundPen(Program.Hex(spec.BodyTop), Math.Max(1.5, 6 * s)), P(90, 174, s), P(166, 174, s));
                dc.DrawLine(RoundPen(Program.Hex(spec.BodyTop), Math.Max(1.5, 6 * s)), P(90, 194, s), P(146, 194, s));
                break;
        }
    }

    private static void DrawShield(DrawingContext dc, double s, IconSpec spec)
    {
        var geo = new PathGeometry();
        var fig = new PathFigure { StartPoint = P(128, 22, s), IsClosed = true };
        fig.Segments.Add(new LineSegment(P(214, 58, s), true));
        fig.Segments.Add(new BezierSegment(P(214, 148, s), P(176, 206, s), P(128, 232, s), true));
        fig.Segments.Add(new BezierSegment(P(80, 206, s), P(42, 148, s), P(42, 58, s), true));
        geo.Figures.Add(fig);
        geo.Freeze();

        var body = Freeze(new LinearGradientBrush(
            Program.Hex(spec.BodyTop), Program.Hex(spec.BodyBottom), new Point(0, 0), new Point(0, 1)));
        dc.DrawGeometry(body, Freeze(new Pen(new SolidColorBrush(Program.HexAlpha(spec.RimHex, 215)), Math.Max(1.0, 3 * s))), geo);
        DrawPolyline(dc, RoundPen(ChalkWhite, Math.Max(2.2, 14 * s)), [P(88, 128, s), P(116, 156, s), P(172, 96, s)]);
    }

    private static void DrawShortcutOverlay(DrawingContext dc, double s, IconSpec spec)
    {
        var badge = R(18, 152, 88, 88, s);
        dc.DrawRoundedRectangle(Freeze(new LinearGradientBrush(Program.Hex(spec.BodyTop), Program.Hex(spec.BodyBottom), new Point(0, 0), new Point(1, 1))),
            Freeze(new Pen(ChalkBrush, Math.Max(1.4, 4.5 * s))), badge, 22 * s, 22 * s);
        var pen = RoundPen(ChalkWhite, Math.Max(2.0, 10 * s));
        dc.DrawLine(pen, P(42, 214, s), P(82, 174, s));
        DrawPolyline(dc, pen, [P(52, 174, s), P(82, 174, s), P(82, 204, s)]);
    }

    private static void DrawPolyline(DrawingContext dc, Pen pen, Point[] pts)
    {
        if (pts.Length < 2) return;
        var g = new PathGeometry();
        var f = new PathFigure { StartPoint = pts[0], IsClosed = false };
        for (int i = 1; i < pts.Length; i++) f.Segments.Add(new LineSegment(pts[i], true));
        g.Figures.Add(f);
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    private static PathGeometry MakePoly(Point[] pts)
    {
        var g = new PathGeometry();
        var f = new PathFigure { StartPoint = pts[0], IsClosed = true };
        for (int i = 1; i < pts.Length; i++) f.Segments.Add(new LineSegment(pts[i], true));
        g.Figures.Add(f);
        g.Freeze();
        return g;
    }

    private static string BuildSvgStub(IconSpec spec) =>
        $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 256 256\" width=\"256\" height=\"256\">" +
        $"<title>{spec.Description}</title>" +
        $"<defs><linearGradient id=\"g\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\">" +
        $"<stop offset=\"0%\" stop-color=\"{spec.BodyTop}\"/><stop offset=\"100%\" stop-color=\"{spec.BodyBottom}\"/>" +
        $"</linearGradient></defs>" +
        $"<rect x=\"28\" y=\"48\" width=\"200\" height=\"160\" rx=\"22\" fill=\"url(#g)\" stroke=\"{spec.RimHex}\" stroke-width=\"3\"/>" +
        $"</svg>";

    private static SolidColorBrush ShadowBrush(byte alpha) => Freeze(new SolidColorBrush(Color.FromArgb(alpha, 8, 12, 18)));
    private static Point P(double x, double y, double s) => new(x * s, y * s);
    private static Size S(double w, double h, double s) => new(w * s, h * s);
    private static Rect R(double x, double y, double w, double h, double s) => new(x * s, y * s, w * s, h * s);
    private static Pen RoundPen(Color c, double t) => Freeze(new Pen(new SolidColorBrush(c), t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round });
    private static Color Lighten(string hex, double amt) { var c = Program.Hex(hex); return Color.FromRgb((byte)Math.Min(255, c.R + (255 - c.R) * amt), (byte)Math.Min(255, c.G + (255 - c.G) * amt), (byte)Math.Min(255, c.B + (255 - c.B) * amt)); }
    private static Color Darken(string hex, double amt) { var c = Program.Hex(hex); return Color.FromRgb((byte)Math.Max(0, c.R * (1 - amt)), (byte)Math.Max(0, c.G * (1 - amt)), (byte)Math.Max(0, c.B * (1 - amt))); }
    private static T Freeze<T>(T obj) where T : Freezable { obj.Freeze(); return obj; }
}
