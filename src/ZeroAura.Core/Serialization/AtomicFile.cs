using System.Text;

namespace ZeroAura.Core.Serialization;

public static class AtomicFile
{
    /// <summary>
    /// Replaces a text file in one step, so a crash or failed write leaves the old content intact.
    /// The previous content is kept at <paramref name="backupPath"/> when one is given.
    /// </summary>
    public static void WriteAllText(string path, string content, string? backupPath = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        byte[] bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content);
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(path)) File.Replace(temp, path, backupPath);
        else File.Move(temp, path);
    }
}
