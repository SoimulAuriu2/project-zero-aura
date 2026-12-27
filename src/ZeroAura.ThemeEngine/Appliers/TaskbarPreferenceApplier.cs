using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.ThemeEngine.Appliers;

public static class TaskbarPreferenceApplier
{
    public const string ExplorerAdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    public const string SearchKey = @"Software\Microsoft\Windows\CurrentVersion\Search";

    public static AuraTaskbarStyle Apply(
        TransactionRecorder recorder,
        AuraThemeManifest manifest,
        ThemeApplyOptions options)
    {
        AuraTaskbarStyle style = options.TaskbarStyleOverride
            ?? (options.TaskbarConfigOverride != null && Enum.TryParse<AuraTaskbarStyle>(options.TaskbarConfigOverride.Style, true, out var cfgStyle)
                ? cfgStyle
                : (Enum.TryParse<AuraTaskbarStyle>(manifest.Preferences.DefaultTaskbarStyle, ignoreCase: true, out var parsed)
                    ? parsed
                    : AuraTaskbarStyle.MinimalTranslucent));

        var cfg = options.TaskbarConfigOverride;
        bool alignCenter = cfg?.AlignCenter ?? (style != AuraTaskbarStyle.Classic);
        bool hideSearch = cfg?.HideSearch ?? (style == AuraTaskbarStyle.FloatingDock);
        bool hideTaskView = cfg?.HideTaskView ?? (style != AuraTaskbarStyle.Classic);
        bool hideWidgets = cfg?.HideWidgets ?? (style != AuraTaskbarStyle.Classic);

        // Supported native per-user Windows 11 taskbar keys (zero explorer.exe injection!)
        recorder.WriteRegistry("HKCU", ExplorerAdvancedKey, "TaskbarAl", alignCenter ? 1 : 0, "DWord");
        recorder.WriteRegistry("HKCU", ExplorerAdvancedKey, "ShowTaskViewButton", hideTaskView ? 0 : 1, "DWord");
        recorder.WriteRegistry("HKCU", ExplorerAdvancedKey, "TaskbarDa", hideWidgets ? 0 : 1, "DWord");
        recorder.WriteRegistry("HKCU", ExplorerAdvancedKey, "TaskbarMn", style == AuraTaskbarStyle.Classic ? 1 : 0, "DWord");

        int searchMode = style switch
        {
            AuraTaskbarStyle.FloatingDock => 0,
            AuraTaskbarStyle.MinimalTranslucent => hideSearch ? 0 : 1,
            _ => hideSearch ? 1 : 2
        };
        recorder.WriteRegistry("HKCU", SearchKey, "SearchboxTaskbarMode", searchMode, "DWord");

        recorder.WriteRegistry("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.TaskbarStyleValue, style.ToString(), "String");
        return style;
    }
}
