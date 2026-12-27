using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZeroAura.Core.Design;

namespace ZeroAura.ThemeEngine.Services;

/// <summary>
/// Live anodized metallic recoloring pipeline for multi-resolution .ico files and WPF previews.
/// Preserves alpha edges, deep shadows, and pure white chalk glyphs while shifting metallic tones.
/// </summary>
public static class IconTintApplier
{
    public static byte[] TintIcoBytes(byte[] icoBytes, string? tintHex)
    {
        if (!AuraIconTintEngine.TryParseTintHex(tintHex, out double targetHue, out double targetSat, out _, out _, out _))
        {
            return icoBytes;
        }

        if (icoBytes.Length < 6 || BitConverter.ToUInt16(icoBytes, 0) != 0 || BitConverter.ToUInt16(icoBytes, 2) != 1)
        {
            return icoBytes;
        }

        ushort count = BitConverter.ToUInt16(icoBytes, 4);
        if (count == 0 || icoBytes.Length < 6 + count * 16)
        {
            return icoBytes;
        }

        var entries = new (byte[] Header16, byte[] Payload)[count];
        for (int i = 0; i < count; i++)
        {
            int off = 6 + i * 16;
            var hdr = new byte[16];
            Array.Copy(icoBytes, off, hdr, 0, 16);
            uint sz = BitConverter.ToUInt32(hdr, 8);
            uint pOff = BitConverter.ToUInt32(hdr, 12);
            if ((ulong)pOff + sz > (ulong)icoBytes.Length || sz > int.MaxValue)
            {
                return icoBytes;
            }

            var payload = new byte[sz];
            Array.Copy(icoBytes, (int)pOff, payload, 0, (int)sz);
            if (payload.Length > 8 && payload[0] == 137 && payload[1] == 80 && payload[2] == 78 && payload[3] == 71)
            {
                payload = TintPngFrame(payload, targetHue, targetSat) ?? payload;
            }
            entries[i] = (hdr, payload);
        }

        using var ms = new MemoryStream(icoBytes.Length + 4096);
        using var bw = new BinaryWriter(ms);
        bw.Write((ushort)0);
        bw.Write((ushort)1);
        bw.Write(count);

        uint nextOffset = (uint)(6 + count * 16);
        foreach (var e in entries)
        {
            Array.Copy(BitConverter.GetBytes((uint)e.Payload.Length), 0, e.Header16, 8, 4);
            Array.Copy(BitConverter.GetBytes(nextOffset), 0, e.Header16, 12, 4);
            bw.Write(e.Header16);
            nextOffset += (uint)e.Payload.Length;
        }

        foreach (var e in entries)
        {
            bw.Write(e.Payload);
        }

        return ms.ToArray();
    }

    public static BitmapSource? RenderPreviewBitmap(string? icoPath, string? tintHex, int preferredSize = 64)
    {
        if (string.IsNullOrWhiteSpace(icoPath) || !File.Exists(icoPath))
        {
            return null;
        }

        try
        {
            using var fs = new FileStream(icoPath!, FileMode.Open, FileAccess.Read, FileShare.Read);
            var decoder = new IconBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
            {
                return null;
            }

            BitmapFrame best = decoder.Frames
                .Where(f => f.PixelWidth >= preferredSize)
                .OrderBy(f => f.PixelWidth)
                .FirstOrDefault()
                ?? decoder.Frames.OrderByDescending(f => f.PixelWidth).First();

            if (!AuraIconTintEngine.TryParseTintHex(tintHex, out double targetHue, out double targetSat, out _, out _, out _))
            {
                if (!best.IsFrozen) best.Freeze();
                return best;
            }

            var conv = new FormatConvertedBitmap(best, PixelFormats.Bgra32, null, 0);
            int w = conv.PixelWidth;
            int h = conv.PixelHeight;
            int stride = w * 4;
            var px = new byte[h * stride];
            conv.CopyPixels(px, stride, 0);

            AuraIconTintEngine.TintBgra32Buffer(px, targetHue, targetSat);

            var outBmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
            outBmp.Freeze();
            return outBmp;
        }
        catch
        {
            return null;
        }
    }

    private static byte[]? TintPngFrame(byte[] pngBytes, double targetHue, double targetSat)
    {
        try
        {
            using var inMs = new MemoryStream(pngBytes);
            var dec = new PngBitmapDecoder(inMs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = dec.Frames[0];
            var conv = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            int w = conv.PixelWidth;
            int h = conv.PixelHeight;
            int stride = w * 4;
            var px = new byte[h * stride];
            conv.CopyPixels(px, stride, 0);

            AuraIconTintEngine.TintBgra32Buffer(px, targetHue, targetSat);

            var outBmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(outBmp));
            using var outMs = new MemoryStream();
            enc.Save(outMs);
            return outMs.ToArray();
        }
        catch
        {
            return null;
        }
    }
}
