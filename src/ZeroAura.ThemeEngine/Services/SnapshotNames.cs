using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;

namespace ZeroAura.ThemeEngine.Services;

/// <summary>Plain names for the restore list, such as "Changed wallpaper".</summary>
public static class SnapshotNames
{
    public static string ForOptions(AuraThemeManifest theme, ThemeApplyOptions o) => Join(theme.Name, new[]
    {
        (o.ApplyAppearance, "colors"), (o.ApplyWallpaper, "wallpaper"), (o.ApplyIcons, "icons"), (o.ApplySounds, "sounds"),
        (o.ApplyTaskbarPreferences, "taskbar"), (o.ApplyCursors, "cursor")
    });

    /// <summary>Snapshots made before 1.6.2 all say "Before applying ...", so their name comes from what they hold.</summary>
    public static string For(RestorationSnapshot s)
    {
        const string oldPrefix = "Before applying ";
        if (!s.Description.StartsWith(oldPrefix, StringComparison.Ordinal)) return s.Description;
        bool Has(string part) => s.RegistryBackups.Any(b => b.KeyPath.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0);
        return Join(s.Description.Substring(oldPrefix.Length), new[]
        {
            (Has(@"Themes\Personalize"), "colors"), (s.RegistryBackups.Any(b => b.ValueName == "WallPaper"), "wallpaper"), (Has("DefaultIcon"), "icons"),
            (Has("AppEvents"), "sounds"), (Has(@"Explorer\Advanced"), "taskbar"), (s.RegistryBackups.Any(b => b.KeyPath == CursorApplier.CursorsKey), "cursor")
        });
    }

    public static string ForRestore(RestorationSnapshot target)
    {
        const string prefix = "Went back to before: ";
        string name = For(target);
        return name.StartsWith(prefix, StringComparison.Ordinal) || name == "Undid a restore" ? "Undid a restore" : prefix + name;
    }

    /// <summary>"FloatingDock" becomes "Floating Dock".</summary>
    public static string Readable(string id) => System.Text.RegularExpressions.Regex.Replace(id, "(?<=[a-z0-9])(?=[A-Z])", " ");

    private static string Join(string theme, IEnumerable<(bool Changed, string Name)> parts)
    {
        var names = parts.Where(p => p.Changed).Select(p => p.Name).ToList();
        return names.Count is 0 or > 3 ? $"Applied {theme}" : "Changed " + string.Join(", ", names);
    }
}
