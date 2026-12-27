using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Abstractions;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.ThemeEngine.Appliers;

public static class CursorApplier
{
    public const string CursorsKey = @"Control Panel\Cursors";

    private static readonly (string RegName, string[] Candidates)[] CursorRoles =
    {
        ("Arrow", new[] { "arrow.cur" }),
        ("Hand", new[] { "hand.cur" }),
        ("IBeam", new[] { "ibeam.cur" }),
        ("Wait", new[] { "wait.ani", "wait.cur" }),
        ("AppStarting", new[] { "appstarting.ani", "appstarting.cur" }),
        ("Crosshair", new[] { "crosshair.cur", "cross.cur" }),
        ("SizeNS", new[] { "sizens.cur" }),
        ("SizeWE", new[] { "sizewe.cur" }),
        ("SizeNWSE", new[] { "sizenwse.cur" }),
        ("SizeNESW", new[] { "sizenesw.cur" }),
        ("SizeAll", new[] { "sizeall.cur" }),
        ("No", new[] { "no.cur" }),
        ("Help", new[] { "help.cur" }),
        ("UpArrow", new[] { "uparrow.cur" }),
        ("NWPen", new[] { "nwpen.cur" }),
        ("Person", new[] { "person.cur" }),
        ("Pin", new[] { "pin.cur" })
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

        var (folderName, displayName, canonicalId) = ResolveScheme(scheme);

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
            string? matchedFile = null;
            string? matchedSrc = null;
            foreach (string candidate in role.Candidates)
            {
                string src = Path.Combine(sourceDir, candidate);
                if (fs.FileExists(src))
                {
                    matchedFile = candidate;
                    matchedSrc = src;
                    break;
                }
            }

            if (matchedFile == null || matchedSrc == null) continue;

            string dest = Path.Combine(targetDir, matchedFile);
            recorder.StageFile(matchedSrc, dest);
            shell.DeleteZoneIdentifier(dest);
            recorder.WriteRegistry("HKCU", CursorsKey, role.RegName, dest, "String");
        }

        recorder.WriteRegistry("HKCU", CursorsKey, "", displayName, "String");
        recorder.WriteRegistry("HKCU", CursorsKey, "Scheme Source", 1, "DWord");
        shell.RefreshCursors();
        return canonicalId;
    }

    private static (string FolderName, string DisplayName, string CanonicalId) ResolveScheme(string scheme)
    {
        if (scheme.Equals("W11ConceptDark", StringComparison.OrdinalIgnoreCase) ||
            scheme.Equals("W11 Concept Dark", StringComparison.OrdinalIgnoreCase))
        {
            return ("w11-concept-dark", "W11 Concept Dark (Jepri Creations)", "W11ConceptDark");
        }
        if (scheme.Equals("W11ConceptLight", StringComparison.OrdinalIgnoreCase) ||
            scheme.Equals("W11 Concept Light", StringComparison.OrdinalIgnoreCase))
        {
            return ("w11-concept-light", "W11 Concept Light (Jepri Creations)", "W11ConceptLight");
        }
        if (scheme.Equals("AuraLight", StringComparison.OrdinalIgnoreCase) ||
            scheme.Equals("Aura Light", StringComparison.OrdinalIgnoreCase))
        {
            return ("aura-light", "Aura Light", "AuraLight");
        }
        return ("aura-dark", "Aura Dark", "AuraDark");
    }
}
