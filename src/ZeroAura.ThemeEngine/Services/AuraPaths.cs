namespace ZeroAura.ThemeEngine.Services;

public sealed class AuraPaths
{
    public AuraPaths(
        string? dataRoot = null,
        string? sharedLockScreenDir = null,
        string? projectZeroInstallDir = null,
        string? projectZeroIconsDir = null)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        DataRoot = string.IsNullOrWhiteSpace(dataRoot)
            ? Path.Combine(localAppData, "ZeroAura")
            : dataRoot!;

        SnapshotsDir = Path.Combine(DataRoot, "Snapshots");
        InstalledRootDir = Path.Combine(DataRoot, "Installed");
        InstalledWallpapersDir = Path.Combine(InstalledRootDir, "Wallpapers");
        InstalledIconsDir = Path.Combine(InstalledRootDir, "Icons");
        InstalledSoundsDir = Path.Combine(InstalledRootDir, "Sounds");
        InstalledCursorsDir = Path.Combine(InstalledRootDir, "Cursors");
        PresetsDir = Path.Combine(DataRoot, "Presets");
        PersonalPresetsDir = Path.Combine(PresetsDir, "Personal");
        CustomThemesDir = Path.Combine(DataRoot, "CustomThemes");
        LogsDir = Path.Combine(DataRoot, "Logs");
        UserWallpapersDir = Path.Combine(DataRoot, "MyWallpapers");
        UpdatesDir = Path.Combine(DataRoot, "Updates");
        StateFilePath = Path.Combine(DataRoot, "state.json");

        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        SharedLockScreenDir = string.IsNullOrWhiteSpace(sharedLockScreenDir)
            ? Path.Combine(string.IsNullOrWhiteSpace(programData) ? @"C:\ProgramData" : programData, "ZeroAura", "LockScreen")
            : sharedLockScreenDir!;

        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        ProjectZeroInstallDir = string.IsNullOrWhiteSpace(projectZeroInstallDir)
            ? Path.Combine(string.IsNullOrWhiteSpace(programFiles) ? @"C:\Program Files" : programFiles, "Project Zero")
            : projectZeroInstallDir!;

        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        ProjectZeroIconsDir = string.IsNullOrWhiteSpace(projectZeroIconsDir)
            ? Path.Combine(string.IsNullOrWhiteSpace(windowsDir) ? @"C:\Windows" : windowsDir, "Web", "ProjectZero", "Icons")
            : projectZeroIconsDir!;
    }

    public string DataRoot { get; }
    public string SnapshotsDir { get; }
    public string InstalledRootDir { get; }
    public string InstalledWallpapersDir { get; }
    public string InstalledIconsDir { get; }
    public string InstalledSoundsDir { get; }
    public string InstalledCursorsDir { get; }
    public string PresetsDir { get; }
    public string PersonalPresetsDir { get; }
    public string CustomThemesDir { get; }
    public string LogsDir { get; }
    public string UserWallpapersDir { get; }
    public string UpdatesDir { get; }
    public string StateFilePath { get; }
    public string SharedLockScreenDir { get; }
    public string ProjectZeroInstallDir { get; }
    public string ProjectZeroIconsDir { get; }

    public bool IsManagedPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized = NormalizeDirPrefix(path);
        return normalized.StartsWith(NormalizeDirPrefix(InstalledRootDir), StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith(NormalizeDirPrefix(SharedLockScreenDir), StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeDirPrefix(string path)
    {
        return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
    }
}
