using System.Security.Cryptography;
using System.Text;
using ZeroAura.Core.Serialization;
using ZeroAura.ThemeEngine.Abstractions;

namespace ZeroAura.ThemeEngine.Platform;

public sealed class WindowsFileSystem : IFileSystem
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public bool FileExists(string path) => File.Exists(path);
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public void CreateDirectory(string path) => Directory.CreateDirectory(path);
    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    public void WriteAllBytes(string path, byte[] bytes)
    {
        EnsureParent(path);
        File.WriteAllBytes(path, bytes);
    }

    public string ReadAllText(string path) => File.ReadAllText(path, Utf8NoBom);

    public void WriteAllText(string path, string content)
    {
        EnsureParent(path);
        File.WriteAllText(path, content, Utf8NoBom);
    }

    public void AppendAllText(string path, string content)
    {
        EnsureParent(path);
        File.AppendAllText(path, content, Utf8NoBom);
    }

    public void ReplaceAllText(string path, string content, string? backupPath) =>
        AtomicFile.WriteAllText(path, content, backupPath);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite = true)
    {
        EnsureParent(destinationPath);
        if (File.Exists(destinationPath))
        {
            var attrs = File.GetAttributes(destinationPath);
            if ((attrs & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System)) != 0)
            {
                File.SetAttributes(destinationPath, FileAttributes.Normal);
            }
        }
        File.Copy(sourcePath, destinationPath, overwrite);
    }

    public void DeleteFile(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }
        var attrs = File.GetAttributes(path);
        if ((attrs & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System)) != 0)
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
        File.Delete(path);
    }

    public IReadOnlyList<string> EnumerateFiles(string directoryPath, string searchPattern = "*", bool recursive = false)
    {
        if (!Directory.Exists(directoryPath))
        {
            return Array.Empty<string>();
        }

        return Directory.EnumerateFiles(
                directoryPath,
                searchPattern,
                recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
            .ToList();
    }

    public string ComputeSha256(string path)
    {
        using var sha = SHA256.Create();
        using var stream = File.OpenRead(path);
        byte[] hash = sha.ComputeHash(stream);
        var sb = new StringBuilder(hash.Length * 2);
        foreach (byte b in hash)
        {
            sb.Append(b.ToString("x2"));
        }
        return sb.ToString();
    }

    public FileAttributes GetFileAttributes(string path) => File.GetAttributes(path);
    public void SetFileAttributes(string path, FileAttributes attributes) => File.SetAttributes(path, attributes);

    public void SetDirectoryReadOnly(string path, bool readOnly)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        var di = new DirectoryInfo(path);
        if (readOnly)
        {
            di.Attributes |= FileAttributes.ReadOnly;
        }
        else
        {
            di.Attributes &= ~FileAttributes.ReadOnly;
        }
    }

    public string GetSpecialFolderPath(Environment.SpecialFolder folder)
    {
        return Environment.GetFolderPath(folder);
    }

    public string GetUserProfilePath()
    {
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    private static void EnsureParent(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }
}
