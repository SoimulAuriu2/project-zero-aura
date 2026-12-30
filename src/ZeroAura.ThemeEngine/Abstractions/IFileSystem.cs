namespace ZeroAura.ThemeEngine.Abstractions;

public interface IFileSystem
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    void CreateDirectory(string path);
    byte[] ReadAllBytes(string path);
    void WriteAllBytes(string path, byte[] bytes);
    string ReadAllText(string path);
    void WriteAllText(string path, string content);
    void ReplaceAllText(string path, string content, string? backupPath);
    void AppendAllText(string path, string content);
    void CopyFile(string sourcePath, string destinationPath, bool overwrite = true);
    void DeleteFile(string path);
    IReadOnlyList<string> EnumerateFiles(string directoryPath, string searchPattern = "*", bool recursive = false);
    string ComputeSha256(string path);
    FileAttributes GetFileAttributes(string path);
    void SetFileAttributes(string path, FileAttributes attributes);
    void SetDirectoryReadOnly(string path, bool readOnly);
    string GetSpecialFolderPath(Environment.SpecialFolder folder);
    string GetUserProfilePath();
}
