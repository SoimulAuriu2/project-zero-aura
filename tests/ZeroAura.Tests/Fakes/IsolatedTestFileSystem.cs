using System.IO;
using System.Security.Cryptography;
using System.Text;
using ZeroAura.ThemeEngine.Abstractions;

namespace ZeroAura.Tests.Fakes;

public sealed class IsolatedTestFileSystem : IFileSystem, IDisposable
{
    public string TempRoot { get; }
    public string ProfileDir { get; }
    public string DataRoot { get; }
    public string SharedLockScreenDir { get; }
    public string ProjectZeroInstallDir { get; }
    public string ProjectZeroIconsDir { get; }
    public string AppDataDir { get; }

    public IsolatedTestFileSystem()
    {
        TempRoot = Path.Combine(Path.GetTempPath(), "ZeroAuraTests_" + Guid.NewGuid().ToString("N"));
        ProfileDir = Path.Combine(TempRoot, "User");
        DataRoot = Path.Combine(ProfileDir, "AppData", "Local", "ZeroAura");
        AppDataDir = Path.Combine(ProfileDir, "AppData", "Roaming");
        SharedLockScreenDir = Path.Combine(TempRoot, "ProgramData", "ZeroAura", "LockScreen");
        ProjectZeroInstallDir = Path.Combine(TempRoot, "Program Files", "Project Zero");
        ProjectZeroIconsDir = Path.Combine(TempRoot, "Windows", "Web", "ProjectZero", "Icons");

        Directory.CreateDirectory(ProfileDir);
        Directory.CreateDirectory(Path.Combine(ProfileDir, "Desktop"));
        Directory.CreateDirectory(Path.Combine(ProfileDir, "Documents"));
        Directory.CreateDirectory(Path.Combine(ProfileDir, "Downloads"));
        Directory.CreateDirectory(Path.Combine(ProfileDir, "Pictures"));
        Directory.CreateDirectory(Path.Combine(ProfileDir, "Music"));
        Directory.CreateDirectory(Path.Combine(ProfileDir, "Videos"));
        Directory.CreateDirectory(Path.Combine(ProfileDir, "Favorites"));
        Directory.CreateDirectory(AppDataDir);
    }

    public bool FileExists(string path) => File.Exists(path);
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public void CreateDirectory(string path) => Directory.CreateDirectory(path);
    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    public void WriteAllBytes(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    public string ReadAllText(string path) => File.ReadAllText(path, Encoding.UTF8);

    public void WriteAllText(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    public void AppendAllText(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.AppendAllText(path, content);
    }

    public void ReplaceAllText(string path, string content, string? backupPath) =>
        ZeroAura.Core.Serialization.AtomicFile.WriteAllText(path, content, backupPath);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        File.Copy(sourcePath, destinationPath, overwrite);
    }

    public void DeleteFile(string path)
    {
        if (!File.Exists(path)) return;
        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path);
    }

    public IReadOnlyList<string> EnumerateFiles(string directoryPath, string searchPattern = "*", bool recursive = false)
    {
        if (!Directory.Exists(directoryPath)) return Array.Empty<string>();
        return Directory.EnumerateFiles(directoryPath, searchPattern, recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).ToList();
    }

    public string ComputeSha256(string path)
    {
        using var sha = SHA256.Create();
        using var s = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(s)).ToLowerInvariant();
    }

    public FileAttributes GetFileAttributes(string path) => File.GetAttributes(path);
    public void SetFileAttributes(string path, FileAttributes attributes) => File.SetAttributes(path, attributes);
    public void SetDirectoryReadOnly(string path, bool readOnly) { }

    public string GetSpecialFolderPath(Environment.SpecialFolder folder) => folder switch
    {
        Environment.SpecialFolder.DesktopDirectory => Path.Combine(ProfileDir, "Desktop"),
        Environment.SpecialFolder.MyDocuments => Path.Combine(ProfileDir, "Documents"),
        Environment.SpecialFolder.MyPictures => Path.Combine(ProfileDir, "Pictures"),
        Environment.SpecialFolder.MyMusic => Path.Combine(ProfileDir, "Music"),
        Environment.SpecialFolder.MyVideos => Path.Combine(ProfileDir, "Videos"),
        Environment.SpecialFolder.Favorites => Path.Combine(ProfileDir, "Favorites"),
        Environment.SpecialFolder.ApplicationData => AppDataDir,
        Environment.SpecialFolder.LocalApplicationData => Path.Combine(ProfileDir, "AppData", "Local"),
        _ => ProfileDir
    };

    public string GetUserProfilePath() => ProfileDir;

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(TempRoot))
            {
                foreach (string f in Directory.EnumerateFiles(TempRoot, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                }
                Directory.Delete(TempRoot, recursive: true);
            }
        }
        catch { }
    }
}
