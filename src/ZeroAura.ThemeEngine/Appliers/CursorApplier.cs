using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Abstractions;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.ThemeEngine.Appliers;

public static class CursorApplier
{
    public const string CursorsKey = @"Control Panel\Cursors";

    private static readonly (string RegName, string FileName)[] CursorRoles =
    {
        ("Arrow", "arrow.cur"),
        ("Hand", "hand.cur"),
        ("IBeam", "ibeam.cur"),
        ("Wait", "wait.cur"),
        ("AppStarting", "appstarting.cur"),
        ("Crosshair", "cross.cur"),
        ("SizeNS", "sizens.cur"),
        ("SizeWE", "sizewe.cur"),
        ("SizeNWSE", "sizenwse.cur"),
        ("SizeNESW", "sizenesw.cur"),
        ("SizeAll", "sizeall.cur"),
        ("No", "no.cur"),
        ("Help", "help.cur"),
        ("UpArrow", "uparrow.cur")
    };

    public static string Apply(
        TransactionRecorder recorder,
        IRegistryStore registry,
        IFileSystem fs,
        IShellNotifier shell,
        AuraPaths paths,
        ThemeCatalogService catalog,
        AuraThemeManifest manifest,
        ThemeApplyOptions options)
    {
        string scheme = (options.CursorSchemeOverride ?? manifest.Assets.CursorScheme ?? "WindowsDefault").Trim();
        if (string.Equals(scheme, "Windows Default", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scheme, "WindowsDefault", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(scheme))
        {
            foreach (var role in CursorRoles)
            {
                var cur = registry.Read("HKCU", CursorsKey, role.RegName);
                if (options.CursorSchemeOverride != null || (cur.Exists && cur.Value is string s && s.IndexOf(@"ZeroAura\Installed\Cursors", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    recorder.WriteRegistry("HKCU", CursorsKey, role.RegName, "", "String");
                }
            }
            recorder.WriteRegistry("HKCU", CursorsKey, "", "", "String");
            recorder.WriteRegistry("HKCU", CursorsKey, "Scheme Source", 0, "DWord");
            shell.RefreshCursors();
            return "WindowsDefault";
        }

        string folderName = scheme.Equals("AuraLight", StringComparison.OrdinalIgnoreCase) || scheme.Equals("Aura Light", StringComparison.OrdinalIgnoreCase)
            ? "aura-light"
            : "aura-dark";
        string displayName = folderName == "aura-light" ? "Aura Light" : "Aura Dark";
        string canonicalId = folderName == "aura-light" ? "AuraLight" : "AuraDark";

        string sourceDir = catalog.ResolveAssetPath($"cursors/{folderName}");
        if (string.IsNullOrWhiteSpace(sourceDir) || !fs.DirectoryExists(sourceDir))
        {
            recorder.AddWarning($"Cursor pack '{folderName}' not found; skipped cursor apply.");
            return "WindowsDefault";
        }

        string targetDir = Path.Combine(paths.InstalledCursorsDir, folderName);
        fs.CreateDirectory(targetDir);

        foreach (var role in CursorRoles)
        {
            string src = Path.Combine(sourceDir, role.FileName);
            if (!fs.FileExists(src)) continue;
            string dest = Path.Combine(targetDir, role.FileName);
            recorder.StageFile(src, dest);
            shell.DeleteZoneIdentifier(dest);
            recorder.WriteRegistry("HKCU", CursorsKey, role.RegName, dest, "String");
        }

        recorder.WriteRegistry("HKCU", CursorsKey, "", displayName, "String");
        recorder.WriteRegistry("HKCU", CursorsKey, "Scheme Source", 1, "DWord");
        shell.RefreshCursors();
        return canonicalId;
    }
}
