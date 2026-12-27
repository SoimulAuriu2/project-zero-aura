using ZeroAura.Core.Design;

namespace ZeroAura.ThemeEngine.Appliers;

public static class AccentPaletteBuilder
{
    public static bool TryHexToAbgrDword(string? hex, out int abgr)
    {
        abgr = 0;
        if (!ContrastMath.TryParseHexColor(hex, out AuraRgb c))
        {
            return false;
        }
        uint packed = 0xFF000000u | ((uint)c.B << 16) | ((uint)c.G << 8) | c.R;
        abgr = unchecked((int)packed);
        return true;
    }

    public static bool TryHexToArgbDword(string? hex, out int argb)
    {
        argb = 0;
        if (!ContrastMath.TryParseHexColor(hex, out AuraRgb c))
        {
            return false;
        }
        uint packed = 0xC4000000u | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        argb = unchecked((int)packed);
        return true;
    }

    public static string AbgrDwordToHex(int abgr)
    {
        uint u = unchecked((uint)abgr);
        byte r = (byte)(u & 0xFF);
        byte g = (byte)((u >> 8) & 0xFF);
        byte b = (byte)((u >> 16) & 0xFF);
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    public static bool TryBuildAccentPaletteBytes(string? hex, out byte[] palette)
    {
        palette = Array.Empty<byte>();
        if (!ContrastMath.TryParseHexColor(hex, out AuraRgb c))
        {
            return false;
        }

        double[] shifts = { 0.68, 0.48, 0.28, 0.0, -0.16, -0.34, -0.54, -0.72 };
        var bytes = new byte[32];
        for (int i = 0; i < 8; i++)
        {
            double f = shifts[i];
            byte sr, sg, sb;
            if (f >= 0.0)
            {
                sr = ClampByte(Math.Round(c.R + (255 - c.R) * f));
                sg = ClampByte(Math.Round(c.G + (255 - c.G) * f));
                sb = ClampByte(Math.Round(c.B + (255 - c.B) * f));
            }
            else
            {
                double scale = 1.0 + f;
                sr = ClampByte(Math.Round(c.R * scale));
                sg = ClampByte(Math.Round(c.G * scale));
                sb = ClampByte(Math.Round(c.B * scale));
            }

            int off = i * 4;
            bytes[off] = sr;
            bytes[off + 1] = sg;
            bytes[off + 2] = sb;
            bytes[off + 3] = 0x00;
        }

        palette = bytes;
        return true;
    }

    private static byte ClampByte(double v) => (byte)(v < 0 ? 0 : (v > 255 ? 255 : v));
}
