using System.Globalization;

namespace ZeroAura.Core.Design;

public readonly struct AuraRgb
{
    public AuraRgb(byte a, byte r, byte g, byte b)
    {
        A = a;
        R = r;
        G = g;
        B = b;
    }

    public byte A { get; }
    public byte R { get; }
    public byte G { get; }
    public byte B { get; }
}

public static class ContrastMath
{
    public static bool TryParseHexColor(string? hex, out AuraRgb color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        string trimmed = hex!.Trim();
        if (!trimmed.StartsWith("#", StringComparison.Ordinal))
        {
            return false;
        }

        string digits = trimmed.Substring(1);
        if (digits.Length != 6 && digits.Length != 8)
        {
            return false;
        }

        if (digits.Length == 6)
        {
            if (byte.TryParse(digits.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
                byte.TryParse(digits.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
                byte.TryParse(digits.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
            {
                color = new AuraRgb(255, r, g, b);
                return true;
            }
            return false;
        }

        if (byte.TryParse(digits.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte a) &&
            byte.TryParse(digits.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r8) &&
            byte.TryParse(digits.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g8) &&
            byte.TryParse(digits.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b8))
        {
            color = new AuraRgb(a, r8, g8, b8);
            return true;
        }

        return false;
    }

    public static AuraRgb ParseHexColor(string hex)
    {
        if (!TryParseHexColor(hex, out AuraRgb color))
        {
            throw new FormatException($"Invalid hex color '{hex}'. Expected #RRGGBB or #AARRGGBB.");
        }
        return color;
    }

    public static double RelativeLuminance(string hex) => RelativeLuminance(ParseHexColor(hex));

    public static double RelativeLuminance(AuraRgb c)
    {
        double r = Linearize(c.R / 255.0);
        double g = Linearize(c.G / 255.0);
        double b = Linearize(c.B / 255.0);
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    public static double ContrastRatio(string hexA, string hexB)
    {
        return ContrastRatio(RelativeLuminance(hexA), RelativeLuminance(hexB));
    }

    private static double ContrastRatio(double l1, double l2)
    {
        double lighter = l1 > l2 ? l1 : l2;
        double darker = l1 > l2 ? l2 : l1;
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>
    /// How strong (0 to 1) a tint directly over the backdrop has to be so text on top reaches the contrast ratio.
    /// Layers are the see-through colors between that tint and the text, lowest first.
    /// </summary>
    public static double TintForContrast(AuraRgb backdrop, AuraRgb tint, AuraRgb ink, double ratio, params AuraRgb[] layers)
    {
        double inkLight = RelativeLuminance(ink);
        for (double strength = 0.0; strength < 1.0; strength += 0.02)
        {
            AuraRgb seen = Over(backdrop, new AuraRgb((byte)Math.Round(strength * 255), tint.R, tint.G, tint.B));
            foreach (AuraRgb layer in layers) seen = Over(seen, layer);
            if (ContrastRatio(inkLight, RelativeLuminance(seen)) >= ratio) return strength;
        }
        return 1.0;
    }

    private static AuraRgb Over(AuraRgb below, AuraRgb above)
    {
        double a = above.A / 255.0;
        byte Mix(byte b, byte t) => (byte)Math.Round(b + (t - b) * a);
        return new AuraRgb(255, Mix(below.R, above.R), Mix(below.G, above.G), Mix(below.B, above.B));
    }

    private static double Linearize(double channel)
    {
        return channel <= 0.03928
            ? channel / 12.92
            : Math.Pow((channel + 0.055) / 1.055, 2.4);
    }
}
