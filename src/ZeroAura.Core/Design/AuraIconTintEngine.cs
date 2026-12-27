using System.Globalization;

namespace ZeroAura.Core.Design;

public sealed class IconTintPreset
{
    public IconTintPreset(string id, string name, string hex)
    {
        Id = id;
        Name = name;
        Hex = hex;
    }

    public string Id { get; }
    public string Name { get; }
    public string Hex { get; }
}

/// <summary>
/// Pure .NET anodized metallic tint engine (multi-target net10.0;net472).
/// Mirrors Project Zero's proven HSL recoloring logic: preserves pure white chalk glyphs
/// (L >= 0.90), deep shadows (L <= 0.08), and alpha edges while smoothly shifting anodized
/// metallic surfaces and accents to any hue and chroma intensity.
/// </summary>
public static class AuraIconTintEngine
{
    public static readonly IReadOnlyList<IconTintPreset> Presets =
    [
        new("default", "Default", "Default"),
        new("ice-blue", "Ice Blue", "#82ACD9"),
        new("sapphire", "Sapphire", "#3B82F6"),
        new("emerald", "Emerald", "#34D399"),
        new("lavender", "Lavender", "#8E7CC3"),
        new("cyan", "Cyan", "#4EA8BE"),
        new("amber", "Amber", "#E5B454"),
        new("rose", "Rose", "#E57382"),
        new("mono", "Titanium", "#808080")
    ];

    public static bool TryParseTintHex(string? hex, out double hueDeg, out double sat, out byte r, out byte g, out byte b)
    {
        hueDeg = 212.0;
        sat = 0.0;
        r = g = b = 0;

        if (string.IsNullOrWhiteSpace(hex) || string.Equals(hex!.Trim(), "Default", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string clean = hex.Trim().TrimStart('#');
        if (clean.Length != 6 ||
            !byte.TryParse(clean.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) ||
            !byte.TryParse(clean.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) ||
            !byte.TryParse(clean.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
        {
            return false;
        }

        RgbToHsl(r, g, b, out hueDeg, out sat, out _);
        return true;
    }

    public static void TintRgbaPixel(byte r, byte g, byte b, byte a, double targetHue, double targetSat, out byte outR, out byte outG, out byte outB)
    {
        outR = r;
        outG = g;
        outB = b;
        if (a == 0)
        {
            return;
        }

        RgbToHsl(r, g, b, out double srcH, out double srcS, out double srcL);

        // Protect pure white chalk glyphs (L >= 0.90) and deep shadows (L <= 0.08)
        double weight;
        if (srcL >= 0.90 || srcL <= 0.08)
        {
            return;
        }
        if (srcL > 0.80)
        {
            weight = (0.90 - srcL) / 0.10;
        }
        else if (srcL < 0.14)
        {
            weight = (srcL - 0.08) / 0.06;
        }
        else
        {
            weight = 1.0;
        }

        if (targetSat < 0.06)
        {
            double monoS = Clamp01(srcS * (1.0 - 0.95 * weight));
            HslToRgb(srcH, monoS, srcL, out outR, out outG, out outB);
            return;
        }

        double newSat;
        if (srcS <= 0.45)
        {
            double metalSat = Clamp(0.16 + targetSat * 0.42, 0.14, 0.56);
            newSat = srcS + (metalSat - srcS) * weight;
        }
        else
        {
            double accentSat = Clamp(0.55 + targetSat * 0.35, 0.50, 0.92);
            newSat = srcS + (accentSat - srcS) * weight;
        }

        double wrappedHue = ((targetHue % 360.0) + 360.0) % 360.0;
        HslToRgb(wrappedHue, Clamp01(newSat), srcL, out outR, out outG, out outB);
    }

    public static void TintBgra32Buffer(byte[] bgra, double targetHue, double targetSat)
    {
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            byte a = bgra[i + 3];
            if (a == 0) continue;
            TintRgbaPixel(bgra[i + 2], bgra[i + 1], bgra[i], a, targetHue, targetSat, out byte r, out byte g, out byte b);
            bgra[i + 2] = r;
            bgra[i + 1] = g;
            bgra[i] = b;
        }
    }

    public static void RgbToHsl(byte r, byte g, byte b, out double hueDeg, out double sat, out double light)
    {
        double rf = r / 255.0;
        double gf = g / 255.0;
        double bf = b / 255.0;
        double max = Math.Max(rf, Math.Max(gf, bf));
        double min = Math.Min(rf, Math.Min(gf, bf));
        light = (max + min) * 0.5;
        double delta = max - min;
        if (delta < 1e-6)
        {
            hueDeg = 0.0;
            sat = 0.0;
            return;
        }

        sat = light > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);
        double h;
        if (Math.Abs(max - rf) < 1e-9) h = (gf - bf) / delta + (gf < bf ? 6.0 : 0.0);
        else if (Math.Abs(max - gf) < 1e-9) h = (bf - rf) / delta + 2.0;
        else h = (rf - gf) / delta + 4.0;
        hueDeg = (h * 60.0) % 360.0;
        if (hueDeg < 0.0) hueDeg += 360.0;
    }

    public static void HslToRgb(double hueDeg, double sat, double light, out byte r, out byte g, out byte b)
    {
        if (sat <= 1e-6)
        {
            byte v = (byte)Math.Round(Clamp01(light) * 255.0);
            r = g = b = v;
            return;
        }

        double h = (((hueDeg % 360.0) + 360.0) % 360.0) / 360.0;
        double q = light < 0.5 ? light * (1.0 + sat) : light + sat - light * sat;
        double p = 2.0 * light - q;
        r = (byte)Math.Round(Clamp01(HueToRgb(p, q, h + 1.0 / 3.0)) * 255.0);
        g = (byte)Math.Round(Clamp01(HueToRgb(p, q, h)) * 255.0);
        b = (byte)Math.Round(Clamp01(HueToRgb(p, q, h - 1.0 / 3.0)) * 255.0);
    }

    private static double HueToRgb(double p, double q, double t)
    {
        if (t < 0.0) t += 1.0;
        if (t > 1.0) t -= 1.0;
        if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
        return p;
    }

    private static double Clamp01(double v) => v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
    private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
}
