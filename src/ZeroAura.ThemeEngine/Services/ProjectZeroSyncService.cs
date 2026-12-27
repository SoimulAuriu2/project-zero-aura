using System.Runtime.Serialization;
using ZeroAura.Core.Serialization;
using ZeroAura.ThemeEngine.Abstractions;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;

namespace ZeroAura.ThemeEngine.Services;

/// <summary>
/// Reads live Windows appearance and Project Zero (Zero Builder / Zero Control) installation state
/// strictly read-only so ZERO AURA complements and syncs with Project Zero instead of overwriting it.
/// </summary>
public sealed class ProjectZeroSyncService
{
    public const string HarmonyRegKey = @"Software\ZeroAura\Harmony";
    public const string ActiveIconOwnerValue = "ActiveIconOwner";
    public const string TaskbarStyleValue = "TaskbarStyle";

    private readonly IRegistryStore _registry;
    private readonly IFileSystem _fs;
    private readonly IShellNotifier _shell;
    private readonly AuraPaths _paths;

    [DataContract]
    private sealed class ProjectZeroVersionDto
    {
        [DataMember(Name = "version")]
        public string? Version { get; set; }

        [DataMember(Name = "iconPack")]
        public string? IconPack { get; set; }

        [DataMember(Name = "iconTintHex")]
        public string? IconTintHex { get; set; }
    }

    public ProjectZeroSyncService(IRegistryStore registry, IFileSystem fs, IShellNotifier shell, AuraPaths paths)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public ProjectZeroHarmonyStatus InspectHarmonyStatus()
    {
        string controlExe = Path.Combine(_paths.ProjectZeroInstallDir, "ProjectZeroControl.exe");
        string versionFile = Path.Combine(_paths.ProjectZeroInstallDir, "version.json");
        bool hasControlExe = _fs.FileExists(controlExe);
        bool hasPzReg = _registry.KeyExists("HKLM", @"SOFTWARE\ProjectZero");
        bool hasPzIcons = _fs.DirectoryExists(_paths.ProjectZeroIconsDir)
            && _fs.EnumerateFiles(_paths.ProjectZeroIconsDir, "*.ico", recursive: false).Count > 0;

        string pzVersion = ReadString(_registry.Read("HKLM", @"SOFTWARE\ProjectZero", "InstalledVersion"));
        string pzIconPack = ReadString(_registry.Read("HKLM", @"SOFTWARE\ProjectZero", "IconPack"));
        string pzIconTint = ReadString(_registry.Read("HKLM", @"SOFTWARE\ProjectZero", "IconTintHex"));

        if (_fs.FileExists(versionFile))
        {
            try
            {
                var dto = AuraJson.Deserialize<ProjectZeroVersionDto>(_fs.ReadAllText(versionFile));
                if (string.IsNullOrWhiteSpace(pzVersion) && !string.IsNullOrWhiteSpace(dto.Version))
                {
                    pzVersion = dto.Version!;
                }
                if (string.IsNullOrWhiteSpace(pzIconPack) && !string.IsNullOrWhiteSpace(dto.IconPack))
                {
                    pzIconPack = dto.IconPack!;
                }
                if (string.IsNullOrWhiteSpace(pzIconTint) && !string.IsNullOrWhiteSpace(dto.IconTintHex))
                {
                    pzIconTint = dto.IconTintHex!;
                }
            }
            catch
            {
                // Ignore malformed version.json cleanly.
            }
        }

        var appsLightRec = _registry.Read("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme");
        bool isDark = appsLightRec.Exists && ConvertToInt(appsLightRec.Value, 1) == 0;

        var transRec = _registry.Read("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency");
        bool transparencyEnabled = !transRec.Exists || ConvertToInt(transRec.Value, 1) != 0;

        var accentRec = _registry.Read("HKCU", @"Software\Microsoft\Windows\DWM", "AccentColor");
        string accentHex = accentRec.Exists
            ? AccentPaletteBuilder.AbgrDwordToHex(ConvertToInt(accentRec.Value, 0))
            : string.Empty;

        string wallpaper = ReadString(_registry.Read("HKCU", @"Control Panel\Desktop", "WallPaper"));

        var alignRec = _registry.Read("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl");
        string alignment = alignRec.Exists && ConvertToInt(alignRec.Value, 1) == 0 ? "Left" : "Center";

        string iconOwner = DetectActiveIconOwner();

        return new ProjectZeroHarmonyStatus
        {
            IsProjectZeroInstalled = hasControlExe || hasPzReg,
            ProjectZeroVersion = pzVersion,
            ProjectZeroControlExePath = hasControlExe ? controlExe : string.Empty,
            ProjectZeroIconsDir = _paths.ProjectZeroIconsDir,
            HasProjectZeroIcons = hasPzIcons,
            IsProjectZeroIconSyncTaskInstalled = _shell.IsScheduledTaskPresent("ProjectZeroIconSync"),
            ProjectZeroIconPack = pzIconPack,
            ProjectZeroIconTintHex = pzIconTint,
            ActiveIconOwner = iconOwner,
            IsDarkMode = isDark,
            IsTransparencyEnabled = transparencyEnabled,
            CurrentWallpaperPath = wallpaper,
            CurrentAccentHex = accentHex,
            TaskbarAlignment = alignment,
            WindowsEdition = _shell.GetWindowsEdition(),
            WindowsBuild = _shell.GetWindowsBuildNumber(),
            IsElevated = _shell.IsProcessElevated()
        };
    }

    private string DetectActiveIconOwner()
    {
        string explicitOwner = ReadString(_registry.Read("HKCU", HarmonyRegKey, ActiveIconOwnerValue));
        if (!string.IsNullOrWhiteSpace(explicitOwner))
        {
            return explicitOwner;
        }

        string cuFolder = ReadString(_registry.Read("HKCU", @"Software\Classes\Folder\DefaultIcon", ""));
        if (cuFolder.IndexOf(@"ZeroAura\Installed\Icons", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "ZeroAura";
        }
        if (cuFolder.IndexOf(@"ProjectZero\Icons", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "ProjectZero";
        }

        string lmShell3 = ReadString(_registry.Read("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons", "3"));
        if (lmShell3.IndexOf(@"ProjectZero\Icons", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "ProjectZero";
        }

        return "WindowsDefault";
    }

    private static string ReadString(RegistryValueRecord record)
    {
        return record.Exists ? (record.Value as string ?? string.Empty) : string.Empty;
    }

    private static int ConvertToInt(object? value, int fallback)
    {
        if (value == null) return fallback;
        if (value is int i) return i;
        try { return Convert.ToInt32(value); }
        catch { return fallback; }
    }
}
