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
        WriteWidgetsButton(recorder, hideWidgets ? 0 : 1);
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

    /// <summary>Current Windows 11 builds deny apps write access to TaskbarDa, so a denial is only a warning.</summary>
    internal static void WriteWidgetsButton(TransactionRecorder recorder, int value)
    {
        try
        {
            recorder.WriteRegistry("HKCU", ExplorerAdvancedKey, "TaskbarDa", value, "DWord");
        }
        catch (UnauthorizedAccessException)
        {
            recorder.AddWarning("Windows blocked changing the taskbar Widgets button. Change it in Settings > Personalization > Taskbar.");
        }
    }
}
