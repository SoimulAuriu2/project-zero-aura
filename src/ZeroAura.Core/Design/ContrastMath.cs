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

    /// <summary>
    /// True when a good part of what is behind the text makes the ink hard to read and the other ink reads better there.
    /// The glass is the see-through color between them. Light text wins a close call: its dark shadow holds up better on a busy photo.
    /// </summary>
    public static bool OtherInkReadsBetter(IReadOnlyList<AuraRgb> behind, AuraRgb glass, AuraRgb ink, AuraRgb other)
    {
        if (behind.Count == 0) return false;
        double inkLight = RelativeLuminance(ink), otherLight = RelativeLuminance(other), sum = 0.0, otherSum = 0.0;
        int poor = 0;
        foreach (AuraRgb cell in behind)
        {
            double seen = RelativeLuminance(Over(cell, glass));
            double contrast = ContrastRatio(inkLight, seen);
            if (contrast < 3.0) poor++;
            sum += contrast;
            otherSum += ContrastRatio(otherLight, seen);
        }
        const double lightBonus = 1.35;
        if (inkLight > otherLight) sum *= lightBonus; else otherSum *= lightBonus;
        return poor * 4 > behind.Count && otherSum > sum;
    }

    /// <summary>Darkens or lightens a color, whichever way the ink goes, only until it stands out. It keeps its hue, so it still looks like a color.</summary>
    public static AuraRgb StandOut(AuraRgb color, AuraRgb ink, AuraRgb behind, double ratio)
    {
        double back = RelativeLuminance(behind);
        if (ContrastRatio(RelativeLuminance(color), back) >= ratio) return color;
        double max = Math.Max(color.R, Math.Max(color.G, color.B)) / 255.0, min = Math.Min(color.R, Math.Min(color.G, color.B)) / 255.0;
        double middle = (max + min) / 2, spread = max - min;
        double vivid = spread <= 0 ? 0 : spread / (1 - Math.Abs(2 * middle - 1));
        // A pale silver would turn into plain grey, so its slight tint gets stronger.
        vivid = Math.Max(vivid, Math.Min(0.45, vivid * 3));
        double end = RelativeLuminance(ink) < back ? 0.0 : 1.0;
        for (double share = 0.05; share < 1.0; share += 0.05)
        {
            double light = middle + (end - middle) * share, reach = (1 - Math.Abs(2 * light - 1)) * vivid;
            byte Channel(byte c) => (byte)Math.Round(255 * Math.Max(0, Math.Min(1, light + (spread <= 0 ? 0 : ((c / 255.0 - middle) / spread) * reach))));
            var moved = new AuraRgb(255, Channel(color.R), Channel(color.G), Channel(color.B));
            if (ContrastRatio(RelativeLuminance(moved), back) >= ratio) return moved;
        }
        return ink;
    }

    public static AuraRgb Over(AuraRgb below, AuraRgb above)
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
