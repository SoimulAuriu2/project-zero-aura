namespace ZeroAura.ThemeEngine.Abstractions;

public interface IShellNotifier
{
    bool SetDesktopWallpaper(string imagePath);
    void BroadcastSettingChange(string area);
    void NotifyShellIconsChanged();
    void NotifyShellIconsChanged(bool rebuildCache, bool restartExplorer);
    void SetTaskbarAutoHide(bool autoHide);
    void SetNativeTaskbarVisible(bool visible);
    void DeleteZoneIdentifier(string filePath);
    void RefreshCursors();
    void MakeSystemFolder(string folderPath);
    bool IsProcessElevated();
    int GetWindowsBuildNumber();
    string GetWindowsEdition();
    bool IsScheduledTaskPresent(string taskName);
}
