using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace ZeroAura.AssetGen.Generators;

internal static class BrandGenerator
{
    private static readonly int[] IconSizes = [16, 24, 32, 48, 64, 128, 256];

    public static void Generate(string assetsRoot)
    {
        string brandDir = Path.Combine(assetsRoot, "brand");
        Directory.CreateDirectory(brandDir);

        // Original SVG emblem: concentric subtle halo + balanced geometric zero ring + diagonal aperture
        File.WriteAllText(Path.Combine(brandDir, "zero-aura-logo-dark.svg"), BuildLogoSvg(isDark: true), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(brandDir, "zero-aura-logo-light.svg"), BuildLogoSvg(isDark: false), new UTF8Encoding(false));

        // 512x512 master PNG
        var masterVisual = DrawBrandEmblem(512, isDarkTile: true);
        Program.SavePng(Program.RenderVisual(masterVisual, 512, 512), Path.Combine(brandDir, "zero-aura-logo-512.png"));

        // Multi-resolution zero-aura.ico
        var frames = new List<(int Size, byte[] PngBytes)>();
        foreach (int size in IconSizes)
        {
            var vis = DrawBrandEmblem(size, isDarkTile: true);
            frames.Add((size, Program.EncodePngBytes(Program.RenderVisual(vis, size, size))));
        }
        IcoWriter.Write(Path.Combine(brandDir, "zero-aura.ico"), frames);

        // WinPE backdrop (1920x1080 JPEG — strictly WinPE branding, zero boot-logo patching)
        var winpeVisual = DrawWinPeBackdrop(1920, 1080);
        Program.SaveJpeg(Program.RenderVisual(winpeVisual, 1920, 1080, applyDither: true), Path.Combine(brandDir, "winpe-aura-bg.jpg"), 92);

        // Minimalist user profile avatars (512x512)
        Program.SavePng(Program.RenderVisual(DrawAvatar(512, "#EFECE4", "#E2DDD1", "#4275A0", "#7BA7CC", "#1B1D22"), 512, 512, true),
            Path.Combine(brandDir, "user-avatar-light.png"));
        Program.SavePng(Program.RenderVisual(DrawAvatar(512, "#191D26", "#232A38", "#82ACD9", "#B4CCE8", "#F2F4F8"), 512, 512, true),
            Path.Combine(brandDir, "user-avatar-dark.png"));
        Program.SavePng(Program.RenderVisual(DrawAvatar(512, "#F2EFF9", "#E5DDF5", "#6E5E9C", "#A495CE", "#1F1B29"), 512, 512, true),
            Path.Combine(brandDir, "user-avatar-lavender.png"));
    }

    private static string BuildLogoSvg(bool isDark)
    {
        string bgStart = isDark ? "#1B1F29" : "#FDFCF9";
        string bgEnd = isDark ? "#111319" : "#EDE9DF";
        string border = isDark ? "#2E3546" : "#D6D0C4";
        string ring = isDark ? "#F2F4F8" : "#1B1D22";
        string accent = isDark ? "#82ACD9" : "#4275A0";
        string halo = isDark ? "#82ACD9" : "#4275A0";

        return $"""
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256" fill="none">
  <defs>
    <linearGradient id="za-bg" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="{bgStart}"/>
      <stop offset="100%" stop-color="{bgEnd}"/>
    </linearGradient>
    <radialGradient id="za-glow" cx="50%" cy="42%" r="52%">
      <stop offset="0%" stop-color="{halo}" stop-opacity="0.28"/>
      <stop offset="100%" stop-color="{halo}" stop-opacity="0"/>
    </radialGradient>
  </defs>
  <rect x="16" y="16" width="224" height="224" rx="54" fill="url(#za-bg)" stroke="{border}" stroke-width="3"/>
  <rect x="16" y="16" width="224" height="224" rx="54" fill="url(#za-glow)"/>
  <circle cx="128" cy="128" r="74" stroke="{halo}" stroke-opacity="0.26" stroke-width="3.5"/>
  <circle cx="128" cy="128" r="48" stroke="{ring}" stroke-width="11.5"/>
  <line x1="98" y1="158" x2="158" y2="98" stroke="{accent}" stroke-opacity="0.24" stroke-width="15" stroke-linecap="round"/>
  <line x1="98" y1="158" x2="158" y2="98" stroke="{accent}" stroke-width="9" stroke-linecap="round"/>
</svg>
""";
    }

    private static DrawingVisual DrawBrandEmblem(int size, bool isDarkTile)
    {
        var visual = new DrawingVisual();
        double s = size / 256.0;
        using var dc = visual.RenderOpen();

        // Rounded tile
        var bg = new LinearGradientBrush(Program.Hex(isDarkTile ? "#1D222D" : "#FDFCF9"), Program.Hex(isDarkTile ? "#101319" : "#ECE7DC"), new Point(0, 0), new Point(1, 1));
        var tileRect = new Rect(14 * s, 14 * s, 228 * s, 228 * s);
        dc.DrawRoundedRectangle(bg, new Pen(new SolidColorBrush(Program.Hex(isDarkTile ? "#31394B" : "#D6D0C4")), Math.Max(1, 3.0 * s)), tileRect, 54 * s, 54 * s);

        // Ambient aura glow
        var glow = new RadialGradientBrush(Program.HexAlpha("#82ACD9", 72), Program.HexAlpha("#82ACD9", 0))
        {
            Center = new Point(0.5, 0.42),
            GradientOrigin = new Point(0.5, 0.42),
            RadiusX = 0.55,
            RadiusY = 0.55
        };
        dc.DrawRoundedRectangle(glow, null, tileRect, 54 * s, 54 * s);

        var center = new Point(128 * s, 128 * s);

        // Outer concentric Aura halo
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Program.HexAlpha("#82ACD9", 68)), Math.Max(1, 3.5 * s)), center, 74 * s, 74 * s);

        // Primary geometric zero ring (slightly thinner for refined architectural elegance)
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Program.Hex(isDarkTile ? "#F2F4F8" : "#1B1D22")), Math.Max(1.6, 11.5 * s)), center, 48 * s, 48 * s);

        // Crisp slender diagonal aperture bar (no thick capsule collar, feels sleek and luminous)
        var barBrush = new LinearGradientBrush(Program.Hex("#B8D4F2"), Program.Hex("#6A98C9"), new Point(0, 1), new Point(1, 0));
        var barPen = new Pen(barBrush, Math.Max(1.5, 9.0 * s))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        // Subtle glow under bar
        var barGlow = new Pen(new SolidColorBrush(Program.HexAlpha("#82ACD9", 56)), Math.Max(2.0, 15.0 * s))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        dc.DrawLine(barGlow, new Point(98 * s, 158 * s), new Point(158 * s, 98 * s));
        dc.DrawLine(barPen, new Point(98 * s, 158 * s), new Point(158 * s, 98 * s));

        return visual;
    }

    private static DrawingVisual DrawWinPeBackdrop(int width, int height)
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();

        // Deep graphite canvas
        var baseGrad = new LinearGradientBrush(
            Program.Hex("#151922"),
            Program.Hex("#0B0D12"),
            new Point(0, 0),
            new Point(1, 1));
        dc.DrawRectangle(baseGrad, null, new Rect(0, 0, width, height));

        // Soft upper-right atmospheric bloom
        var glow1 = new RadialGradientBrush(Program.HexAlpha("#638EB8", 52), Program.HexAlpha("#638EB8", 0))
        {
            Center = new Point(0.76, 0.24),
            GradientOrigin = new Point(0.76, 0.24),
            RadiusX = 0.48,
            RadiusY = 0.62
        };
        dc.DrawRectangle(glow1, null, new Rect(0, 0, width, height));

        // Soft lower-left subtle violet-slate depth
        var glow2 = new RadialGradientBrush(Program.HexAlpha("#6B6496", 34), Program.HexAlpha("#6B6496", 0))
        {
            Center = new Point(0.18, 0.82),
            GradientOrigin = new Point(0.18, 0.82),
            RadiusX = 0.50,
            RadiusY = 0.55
        };
        dc.DrawRectangle(glow2, null, new Rect(0, 0, width, height));

        // Faint geometric Aura halo rings in lower-right for subtle WinPE identity
        var center = new Point(width * 0.78, height * 0.52);
        for (int i = 1; i <= 3; i++)
        {
            byte alpha = (byte)(24 - i * 5);
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(Program.HexAlpha("#B6CCE4", alpha)), 1.6), center, i * 210, i * 210);
        }

        // Subtle curved silk sweep along bottom
        var sweepGeo = new PathGeometry();
        var fig = new PathFigure { StartPoint = new Point(-100, height * 0.78), IsClosed = true };
        fig.Segments.Add(new BezierSegment(
            new Point(width * 0.28, height * 0.56),
            new Point(width * 0.68, height * 0.96),
            new Point(width + 120, height * 0.72), true));
        fig.Segments.Add(new LineSegment(new Point(width + 120, height + 60), true));
        fig.Segments.Add(new LineSegment(new Point(-100, height + 60), true));
        sweepGeo.Figures.Add(fig);
        var sweepBrush = new LinearGradientBrush(
            Program.HexAlpha("#82ACD9", 26),
            Program.HexAlpha("#151922", 0),
            new Point(0, 0),
            new Point(0, 1));
        dc.DrawGeometry(sweepBrush, null, sweepGeo);

        return visual;
    }

    private static DrawingVisual DrawAvatar(int size, string bgTop, string bgBottom, string accent, string accentLight, string ink)
    {
        var visual = new DrawingVisual();
        double s = size / 512.0;
        using var dc = visual.RenderOpen();

        var bg = new LinearGradientBrush(Program.Hex(bgTop), Program.Hex(bgBottom), new Point(0, 0), new Point(1, 1));
        dc.DrawRectangle(bg, null, new Rect(0, 0, size, size));

        // Soft upper halo
        var glow = new RadialGradientBrush(Program.HexAlpha(accentLight, 85), Program.HexAlpha(accentLight, 0))
        {
            Center = new Point(0.5, 0.28),
            GradientOrigin = new Point(0.5, 0.28),
            RadiusX = 0.65,
            RadiusY = 0.65
        };
        dc.DrawRectangle(glow, null, new Rect(0, 0, size, size));

        // Subtle outer ring
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Program.HexAlpha(accent, 42)), 4 * s), new Point(256 * s, 256 * s), 196 * s, 196 * s);

        // Minimalist geometric profile silhouette
        var personBrush = new LinearGradientBrush(Program.Hex(accent), Program.Hex(ink), new Point(0.5, 0), new Point(0.5, 1));
        dc.DrawEllipse(personBrush, null, new Point(256 * s, 198 * s), 68 * s, 68 * s);

        var bodyGeo = new PathGeometry();
        var fig = new PathFigure { StartPoint = new Point(132 * s, 408 * s), IsClosed = true };
        fig.Segments.Add(new BezierSegment(
            new Point(132 * s, 314 * s),
            new Point(188 * s, 290 * s),
            new Point(256 * s, 290 * s), true));
        fig.Segments.Add(new BezierSegment(
            new Point(324 * s, 290 * s),
            new Point(380 * s, 314 * s),
            new Point(380 * s, 408 * s), true));
        fig.Segments.Add(new ArcSegment(new Point(132 * s, 408 * s), new Size(190 * s, 190 * s), 0, false, SweepDirection.Clockwise, true));
        bodyGeo.Figures.Add(fig);
        dc.DrawGeometry(personBrush, null, bodyGeo);

        return visual;
    }
}
