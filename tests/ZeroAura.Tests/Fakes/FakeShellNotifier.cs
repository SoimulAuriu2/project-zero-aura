using ZeroAura.ThemeEngine.Abstractions;

namespace ZeroAura.Tests.Fakes;

public sealed class FakeShellNotifier : IShellNotifier
{
    public bool IsElevated { get; set; }
    public int WindowsBuild { get; set; } = 26300;
    public string WindowsEdition { get; set; } = "Professional";
    public HashSet<string> ScheduledTasks { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? LastWallpaperPath { get; private set; }
    public List<string> Broadcasts { get; } = new();
    public int IconNotifyCount { get; private set; }
    public bool LastRebuildCache { get; private set; }
    public bool LastRestartExplorer { get; private set; }
    public bool? LastTaskbarAutoHide { get; private set; }
    public bool? LastNativeTaskbarVisible { get; private set; }
    public int CursorRefreshCount { get; private set; }
    public List<string> StrippedZonePaths { get; } = new();
    public List<string> SystemFolders { get; } = new();

    public bool SetDesktopWallpaper(string imagePath)
    {
        LastWallpaperPath = imagePath;
        return true;
    }

    public void BroadcastSettingChange(string area) => Broadcasts.Add(area);
    public void NotifyShellIconsChanged() => NotifyShellIconsChanged(false, false);

    public void NotifyShellIconsChanged(bool rebuildCache, bool restartExplorer)
    {
        IconNotifyCount++;
        LastRebuildCache = rebuildCache;
        LastRestartExplorer = restartExplorer;
    }

    public void DeleteZoneIdentifier(string filePath) => StrippedZonePaths.Add(filePath);
    public void SetTaskbarAutoHide(bool autoHide) => LastTaskbarAutoHide = autoHide;
    public void SetNativeTaskbarVisible(bool visible) => LastNativeTaskbarVisible = visible;
    public void RefreshCursors() => CursorRefreshCount++;
    public void MakeSystemFolder(string folderPath) => SystemFolders.Add(folderPath);
    public bool IsProcessElevated() => IsElevated;
    public int GetWindowsBuildNumber() => WindowsBuild;
    public string GetWindowsEdition() => WindowsEdition;
    public bool IsScheduledTaskPresent(string taskName) => ScheduledTasks.Contains(taskName);
}
