using System.Runtime.Serialization;
using ZeroAura.Core.Models;

namespace ZeroAura.ThemeEngine.Models;

public sealed class ThemeApplyOptions
{
    public bool ApplyAppearance { get; set; } = true;
    public AuraAppearanceMode? AppearanceModeOverride { get; set; }
    public string? AccentHexOverride { get; set; }
    public bool? EnableTransparencyOverride { get; set; }

    public bool ApplyWallpaper { get; set; } = true;
    public string? WallpaperPathOverride { get; set; }
    public bool UseLaptopWallpaper { get; set; }

    // Explicitly opt-in so standard theme apply never requires Administrator elevation
    public bool ApplyLockScreen { get; set; }

    public bool ApplyIcons { get; set; } = true;
    public AuraIconMode? IconModeOverride { get; set; }
    public string? IconTintHexOverride { get; set; }
    public bool RestartExplorerForIcons { get; set; }

    public bool ApplySounds { get; set; } = true;
    public bool DisableAllSounds { get; set; }

    public bool ApplyTaskbarPreferences { get; set; } = true;
    public AuraTaskbarStyle? TaskbarStyleOverride { get; set; }
    public AuraTaskbarConfig? TaskbarConfigOverride { get; set; }
    public bool RestartExplorerForTaskbar { get; set; } = true;

    public bool ApplyCursors { get; set; }
    public string? CursorSchemeOverride { get; set; }
    public string? FontFamilyOverride { get; set; }
    public bool DryRun { get; set; }

    /// <summary>Name shown in the restore list; made from the options when empty.</summary>
    public string? Description { get; set; }
    /// <summary>Settings before the change, for callers that save their new choices before applying them.</summary>
    public AuraUserState? PreviousState { get; set; }
    /// <summary>The change also replaced widgets and dock.</summary>
    public bool ChangesLayout { get; set; }
}

public sealed class ThemeApplyProgress
{
    public ThemeApplyProgress(int percent, string stage, string detail)
    {
        Percent = percent;
        Stage = stage;
        Detail = detail;
    }

    public int Percent { get; }
    public string Stage { get; }
    public string Detail { get; }
}

public sealed class ThemeApplyResult
{
    public bool Succeeded { get; set; }
    public bool RolledBack { get; set; }
    public bool IsDryRun { get; set; }
    public bool Verified { get; set; }
    public string SnapshotId { get; set; } = string.Empty;
    public string? SnapshotPath { get; set; }
    public List<string> AppliedSteps { get; set; } = new();
    public List<string> PlannedActions { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public List<string> Errors { get; set; } = new();
}

public sealed class RestoreResult
{
    public bool Succeeded { get; set; }
    public int RestoredRegistryValues { get; set; }
    public int DeletedRegistryValues { get; set; }
    public int RemovedZeroAuraFiles { get; set; }
    public int RestoredOriginalFiles { get; set; }
    public List<string> Warnings { get; set; } = new();
    public List<string> Errors { get; set; } = new();
}

public sealed class ProjectZeroHarmonyStatus
{
    public bool IsProjectZeroInstalled { get; set; }
    public string ProjectZeroVersion { get; set; } = string.Empty;
    public string ProjectZeroControlExePath { get; set; } = string.Empty;
    public string ProjectZeroIconsDir { get; set; } = string.Empty;
    public bool HasProjectZeroIcons { get; set; }
    public bool IsProjectZeroIconSyncTaskInstalled { get; set; }
    public string ProjectZeroIconPack { get; set; } = string.Empty;
    public string ProjectZeroIconTintHex { get; set; } = string.Empty;
    public string ActiveIconOwner { get; set; } = "WindowsDefault";
    public bool IsDarkMode { get; set; }
    public bool IsTransparencyEnabled { get; set; }
    public string CurrentWallpaperPath { get; set; } = string.Empty;
    public string CurrentAccentHex { get; set; } = string.Empty;
    public string TaskbarAlignment { get; set; } = "Center";
    public string WindowsEdition { get; set; } = string.Empty;
    public int WindowsBuild { get; set; }
    public bool IsElevated { get; set; }
}

[DataContract]
public sealed class AuraUserState
{
    [DataMember(Name = "schemaVersion", Order = 1)]
    public string SchemaVersion { get; set; } = "1.0";

    [DataMember(Name = "activeThemeId", Order = 2)]
    public string ActiveThemeId { get; set; } = "aura-dark";

    [DataMember(Name = "activeAppearanceMode", Order = 3)]
    public string ActiveAppearanceMode { get; set; } = nameof(AuraAppearanceMode.Dark);

    [DataMember(Name = "activeAccentHex", Order = 4)]
    public string ActiveAccentHex { get; set; } = string.Empty;

    [DataMember(Name = "activeWallpaperPath", Order = 5)]
    public string ActiveWallpaperPath { get; set; } = string.Empty;

    [DataMember(Name = "activeIconMode", Order = 6)]
    public string ActiveIconMode { get; set; } = nameof(AuraIconMode.ZeroAura);

    [DataMember(Name = "activeSoundScheme", Order = 7)]
    public string ActiveSoundScheme { get; set; } = "ZeroAura";

    [DataMember(Name = "activeTaskbarStyle", Order = 8)]
    public string ActiveTaskbarStyle { get; set; } = nameof(AuraTaskbarStyle.MinimalTranslucent);

    [DataMember(Name = "reducedMotion", Order = 9)]
    public bool ReducedMotion { get; set; }

    [DataMember(Name = "reducedTransparency", Order = 10)]
    public bool ReducedTransparency { get; set; }

    [DataMember(Name = "lastSnapshotId", Order = 11)]
    public string LastSnapshotId { get; set; } = string.Empty;

    [DataMember(Name = "updatedUtc", Order = 12)]
    public string UpdatedUtc { get; set; } = string.Empty;

    [DataMember(Name = "wallpaperTransition", Order = 13)]
    public string WallpaperTransition { get; set; } = nameof(AuraWallpaperTransition.Grow);

    [DataMember(Name = "activeIconTintHex", Order = 14)]
    public string ActiveIconTintHex { get; set; } = "Default";

    [DataMember(Name = "activeCursorScheme", Order = 15)]
    public string ActiveCursorScheme { get; set; } = "WindowsDefault";

    [DataMember(Name = "preferredFontFamily", Order = 16)]
    public string PreferredFontFamily { get; set; } = "Segoe UI Variable Display, Segoe UI";

    [DataMember(Name = "taskbarHideSearch", Order = 17)]
    public bool TaskbarHideSearch { get; set; } = true;

    [DataMember(Name = "taskbarHideTaskView", Order = 18)]
    public bool TaskbarHideTaskView { get; set; } = true;

    [DataMember(Name = "taskbarHideWidgets", Order = 19)]
    public bool TaskbarHideWidgets { get; set; } = true;

    [DataMember(Name = "widgets", Order = 20)]
    public AuraWidgetConfig Widgets { get; set; } = new();

    [DataMember(Name = "floatingDockEnabled", Order = 21)]
    public bool FloatingDockEnabled { get; set; }

    [DataMember(Name = "replaceNativeTaskbar", Order = 22)]
    public bool? ReplaceNativeTaskbar { get; set; }

    [DataMember(Name = "pinnedDockApps", Order = 23)]
    public List<AuraDockAppItem> PinnedDockApps { get; set; } = new();

    [DataMember(Name = "launchAtStartup", Order = 24)]
    public bool? LaunchAtStartup { get; set; }

    [DataMember(Name = "keepRunningInTray", Order = 25)]
    public bool? KeepRunningInTray { get; set; }

    [DataMember(Name = "autoPauseInGames", Order = 26)]
    public bool? AutoPauseInGames { get; set; }

    [DataMember(Name = "customStartMenuEnabled", Order = 27)]
    public bool CustomStartMenuEnabled { get; set; }

    [DataMember(Name = "startMenuHookWinKey", Order = 28)]
    public bool? StartMenuHookWinKey { get; set; }

    [DataMember(Name = "startMenuLayout", Order = 29)]
    public string? StartMenuLayout { get; set; }

    [DataMember(Name = "startMenuOpacity", Order = 30)]
    public double? StartMenuOpacity { get; set; }

    [DataMember(Name = "startMenuShowQuickFolders", Order = 31)]
    public bool? StartMenuShowQuickFolders { get; set; }

    [DataMember(Name = "startMenuShowAllApps", Order = 32)]
    public bool? StartMenuShowAllApps { get; set; }

    /// <summary>The page ZERO AURA was on last, so it opens there again.</summary>
    [DataMember(Name = "lastPage", Order = 33)]
    public int LastPage { get; set; }

    [DataMember(Name = "dockHideWhenCovered", Order = 34)]
    public bool? DockHideWhenCovered { get; set; }

    /// <summary>The video playing behind the desktop icons, or empty for none.</summary>
    [DataMember(Name = "liveWallpaperPath", Order = 35)]
    public string? LiveWallpaperPath { get; set; }

    [DataMember(Name = "liveWallpaperPluggedOnly", Order = 36)]
    public bool? LiveWallpaperPluggedOnly { get; set; }
}

public sealed class ThemeDiscoveryItem
{
    public ThemeDiscoveryItem(AuraThemeManifest manifest, string themeDirectory, string manifestPath)
    {
        Manifest = manifest;
        ThemeDirectory = themeDirectory;
        ManifestPath = manifestPath;
    }

    public AuraThemeManifest Manifest { get; }
    public string ThemeDirectory { get; }
    public string ManifestPath { get; }
}

public sealed class ThemeCatalogLoadResult
{
    public List<ThemeDiscoveryItem> Themes { get; } = new();
    public List<string> RejectedDiagnostics { get; } = new();
}
