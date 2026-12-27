using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZeroAura.AssetGen.Generators;

/// <summary>
/// Generates original crisp 32x32 32-bit BGRA Windows .cur cursor packs (AuraDark and AuraLight)
/// using standard uncompressed DIB format + 1-bit AND mask for 100% compatibility across all
/// Windows 10 and Windows 11 builds via LoadCursorFromFileW / SPI_SETCURSORS.
/// </summary>
internal static class CursorGenerator
{
    private const int CurSize = 32;

    private sealed record CursorSpec(string Role, string FileName, ushort HotX, ushort HotY);

    private static readonly CursorSpec[] Specs =
    [
        new("Arrow", "arrow.cur", 4, 2),
        new("Hand", "hand.cur", 12, 4),
        new("IBeam", "ibeam.cur", 16, 16),
        new("Wait", "wait.cur", 16, 16),
        new("AppStarting", "appstarting.cur", 4, 2),
        new("Crosshair", "cross.cur", 16, 16),
        new("SizeNS", "sizens.cur", 16, 16),
        new("SizeWE", "sizewe.cur", 16, 16),
        new("SizeNWSE", "sizenwse.cur", 16, 16),
        new("SizeNESW", "sizenesw.cur", 16, 16),
        new("SizeAll", "sizeall.cur", 16, 16),
        new("No", "no.cur", 16, 16),
        new("Help", "help.cur", 4, 2),
        new("UpArrow", "uparrow.cur", 16, 4)
    ];

    public static void Generate(string assetsRoot)
    {
        // Only Jepri Creations W11 Concept Dark & Light and Windows Default are shipped.
        string json =
            "{\r\n" +
            "  \"schemaVersion\": \"1.0\",\r\n" +
            "  \"schemes\": [\r\n" +
            "    { \"id\": \"WindowsDefault\", \"name\": \"Windows Default\", \"folder\": \"\" },\r\n" +
            "    { \"id\": \"W11ConceptDark\", \"name\": \"W11 Concept Dark\", \"folder\": \"cursors/w11-concept-dark\", \"author\": \"Jepri Creations\", \"url\": \"https://www.deviantart.com/jepricreations\" },\r\n" +
            "    { \"id\": \"W11ConceptLight\", \"name\": \"W11 Concept Light\", \"folder\": \"cursors/w11-concept-light\", \"author\": \"Jepri Creations\", \"url\": \"https://www.deviantart.com/jepricreations\" }\r\n" +
            "  ]\r\n" +
            "}\r\n";
        Directory.CreateDirectory(Path.Combine(assetsRoot, "cursors"));
        File.WriteAllText(Path.Combine(assetsRoot, "cursors", "cursors.json"), json, new System.Text.UTF8Encoding(false));
    }

    private static void GeneratePack(string dir, bool isDark)
    {
        Directory.CreateDirectory(dir);
        Color body = isDark ? Color.FromRgb(0x1B, 0x20, 0x2A) : Color.FromRgb(0xFA, 0xFB, 0xFE);
        Color outline = isDark ? Color.FromRgb(0xF2, 0xF5, 0xFA) : Color.FromRgb(0x1A, 0x20, 0x2C);
        Color accent = isDark ? Color.FromRgb(0x82, 0xAC, 0xD9) : Color.FromRgb(0x42, 0x75, 0xA0);

        foreach (var spec in Specs)
        {
            var visual = DrawCursor(spec.Role, body, outline, accent);
            var bmp = Program.RenderVisual(visual, CurSize, CurSize);
            WriteCurFile(Path.Combine(dir, spec.FileName), bmp, spec.HotX, spec.HotY);
        }
    }

    private static DrawingVisual DrawCursor(string role, Color body, Color outline, Color accent)
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();
        var bodyB = new SolidColorBrush(body); bodyB.Freeze();
        var outP = new Pen(new SolidColorBrush(outline), 1.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; outP.Freeze();
        var accB = new SolidColorBrush(accent); accB.Freeze();
        var accP = new Pen(accB, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; accP.Freeze();

        switch (role)
        {
            case "Arrow":
            case "AppStarting":
            case "Help":
                var arrow = MakePoly([new(4, 2), new(4, 24), new(9.5, 19), new(13.5, 27), new(16.5, 25.5), new(12.5, 17.5), new(19.5, 17.5)]);
                dc.DrawGeometry(bodyB, outP, arrow);
                dc.DrawEllipse(accB, null, new Point(8.5, 11.5), 1.6, 1.6);
                if (role == "AppStarting")
                {
                    dc.DrawEllipse(null, outP, new Point(23, 23), 5.5, 5.5);
                    dc.DrawArcCheck(accP, new Point(23, 23), 5.5);
                }
                else if (role == "Help")
                {
                    var ft = new FormattedText("?", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"), 12, accB, 1.0);
                    dc.DrawText(ft, new Point(21, 14));
                }
                break;

            case "Hand":
                dc.DrawRoundedRectangle(bodyB, outP, new Rect(10, 4, 4.5, 14), 2.2, 2.2);
                dc.DrawRoundedRectangle(bodyB, outP, new Rect(8, 13, 15, 14), 5, 5);
                dc.DrawRoundedRectangle(bodyB, outP, new Rect(5.5, 16, 4.5, 8), 2.2, 2.2);
                dc.DrawEllipse(accB, null, new Point(12.2, 6.2), 1.4, 1.4);
                break;

            case "IBeam":
                dc.DrawLine(outP, new Point(12, 6), new Point(20, 6));
                dc.DrawLine(outP, new Point(12, 26), new Point(20, 26));
                dc.DrawLine(outP, new Point(16, 6), new Point(16, 26));
                dc.DrawEllipse(accB, null, new Point(16, 16), 1.8, 1.8);
                break;

            case "Wait":
                dc.DrawEllipse(bodyB, outP, new Point(16, 16), 9.5, 9.5);
                dc.DrawArcCheck(accP, new Point(16, 16), 9.5);
                break;

            case "Crosshair":
                dc.DrawLine(outP, new Point(16, 4), new Point(16, 12));
                dc.DrawLine(outP, new Point(16, 20), new Point(16, 28));
                dc.DrawLine(outP, new Point(4, 16), new Point(12, 16));
                dc.DrawLine(outP, new Point(20, 16), new Point(28, 16));
                dc.DrawEllipse(accB, null, new Point(16, 16), 2.0, 2.0);
                break;

            case "SizeNS":
                dc.DrawLine(outP, new Point(16, 6), new Point(16, 26));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(11, 10), new(16, 4), new(21, 10)]));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(11, 22), new(16, 28), new(21, 22)]));
                dc.DrawEllipse(accB, null, new Point(16, 16), 1.6, 1.6);
                break;

            case "SizeWE":
                dc.DrawLine(outP, new Point(6, 16), new Point(26, 16));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(10, 11), new(4, 16), new(10, 21)]));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(22, 11), new(28, 16), new(22, 21)]));
                dc.DrawEllipse(accB, null, new Point(16, 16), 1.6, 1.6);
                break;

            case "SizeNWSE":
                dc.DrawLine(outP, new Point(8, 8), new Point(24, 24));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(6, 13), new(6, 6), new(13, 6)]));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(19, 26), new(26, 26), new(26, 19)]));
                dc.DrawEllipse(accB, null, new Point(16, 16), 1.6, 1.6);
                break;

            case "SizeNESW":
                dc.DrawLine(outP, new Point(24, 8), new Point(8, 24));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(19, 6), new(26, 6), new(26, 13)]));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(6, 19), new(6, 26), new(13, 26)]));
                dc.DrawEllipse(accB, null, new Point(16, 16), 1.6, 1.6);
                break;

            case "SizeAll":
                dc.DrawLine(outP, new Point(16, 6), new Point(16, 26));
                dc.DrawLine(outP, new Point(6, 16), new Point(26, 16));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(12, 9), new(16, 4), new(20, 9)]));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(12, 23), new(16, 28), new(20, 23)]));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(9, 12), new(4, 16), new(9, 20)]));
                dc.DrawGeometry(bodyB, outP, MakePoly([new(23, 12), new(28, 16), new(23, 20)]));
                dc.DrawEllipse(accB, null, new Point(16, 16), 2.0, 2.0);
                break;

            case "No":
                dc.DrawEllipse(bodyB, new Pen(new SolidColorBrush(Color.FromRgb(0xE5, 0x73, 0x82)), 2.6), new Point(16, 16), 9.5, 9.5);
                dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(0xE5, 0x73, 0x82)), 2.6), new Point(9.5, 22.5), new Point(22.5, 9.5));
                break;

            case "UpArrow":
                var up = MakePoly([new(16, 4), new(24, 14), new(19, 14), new(19, 28), new(13, 28), new(13, 14), new(8, 14)]);
                dc.DrawGeometry(bodyB, outP, up);
                dc.DrawEllipse(accB, null, new Point(16, 10), 1.6, 1.6);
                break;
        }

        return visual;
    }

    private static void DrawArcCheck(this DrawingContext dc, Pen pen, Point center, double r)
    {
        var g = new PathGeometry();
        var f = new PathFigure { StartPoint = new Point(center.X, center.Y - r), IsClosed = false };
        f.Segments.Add(new ArcSegment(new Point(center.X + r, center.Y), new Size(r, r), 0, false, SweepDirection.Clockwise, true));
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

    private static void WriteCurFile(string path, BitmapSource bmp, ushort hotX, ushort hotY)
    {
        int w = CurSize;
        int h = CurSize;
        int stride = w * 4;
        var bgra = new byte[stride * h];
        bmp.CopyPixels(bgra, stride, 0);

        int dibHeaderSize = 40;
        int xorBytes = w * h * 4;
        int andRowBytes = ((w + 31) / 32) * 4;
        int andBytes = andRowBytes * h;
        int imageDataSize = dibHeaderSize + xorBytes + andBytes;

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var bw = new BinaryWriter(fs);

        // ICONDIR (type 2 = CUR)
        bw.Write((ushort)0);
        bw.Write((ushort)2);
        bw.Write((ushort)1);

        // ICONDIRENTRY
        bw.Write((byte)w);
        bw.Write((byte)h);
        bw.Write((byte)0);
        bw.Write((byte)0);
        bw.Write(hotX);
        bw.Write(hotY);
        bw.Write((uint)imageDataSize);
        bw.Write((uint)22); // 6 + 16

        // BITMAPINFOHEADER
        bw.Write((uint)dibHeaderSize);
        bw.Write(w);
        bw.Write(h * 2); // height doubled for XOR + AND masks
        bw.Write((ushort)1);
        bw.Write((ushort)32);
        bw.Write((uint)0); // BI_RGB uncompressed
        bw.Write((uint)(xorBytes + andBytes));
        bw.Write(0);
        bw.Write(0);
        bw.Write((uint)0);
        bw.Write((uint)0);

        // XOR bitmap (bottom-up 32-bit BGRA)
        for (int y = h - 1; y >= 0; y--)
        {
            bw.Write(bgra, y * stride, stride);
        }

        // AND mask (bottom-up 1-bit transparency fallback)
        var andMask = new byte[andBytes];
        for (int y = h - 1; y >= 0; y--)
        {
            int dstRow = (h - 1 - y) * andRowBytes;
            for (int x = 0; x < w; x++)
            {
                byte alpha = bgra[y * stride + x * 4 + 3];
                if (alpha < 128)
                {
                    andMask[dstRow + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
            }
        }
        bw.Write(andMask);
    }
}
