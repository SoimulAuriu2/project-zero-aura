using System.IO;

namespace ZeroAura.AssetGen.Generators;

/// <summary>
/// Writes standards-compliant multi-resolution PNG-in-ICO files (16..256 px).
/// </summary>
internal static class IcoWriter
{
    public static void Write(string outputPath, IReadOnlyList<(int Size, byte[] PngBytes)> frames)
    {
        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var bw = new BinaryWriter(fs);

        // ICONDIR header (6 bytes)
        bw.Write((ushort)0); // reserved
        bw.Write((ushort)1); // image type: 1 = icon
        bw.Write((ushort)frames.Count);

        int offset = 6 + (frames.Count * 16);
        foreach (var (size, png) in frames)
        {
            byte dim = size >= 256 ? (byte)0 : (byte)size;
            bw.Write(dim);              // width
            bw.Write(dim);              // height
            bw.Write((byte)0);          // color palette count
            bw.Write((byte)0);          // reserved
            bw.Write((ushort)1);        // color planes
            bw.Write((ushort)32);       // bits per pixel
            bw.Write((uint)png.Length); // image byte length
            bw.Write((uint)offset);     // offset from beginning of file
            offset += png.Length;
        }

        foreach (var (_, png) in frames)
        {
            bw.Write(png);
        }
    }
}
