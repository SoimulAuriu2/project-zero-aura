using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Abstractions;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.ThemeEngine.Appliers;

public static class SoundSchemeApplier
{
    public const string SchemesRootKey = @"AppEvents\Schemes";
    public const string SchemeNamesKey = @"AppEvents\Schemes\Names";
    public const string AppsKey = @"AppEvents\Schemes\Apps";
    public const string DefaultAppsKey = @"AppEvents\Schemes\Apps\.Default";

    private static readonly (string EventName, string FileName)[] AliasEvents =
    {
        ("SystemAsterisk", "aura-notify.wav"),
        ("SystemExclamation", "aura-reminder.wav"),
        ("Notification.IM", "aura-notify.wav")
    };

    public static string Apply(
        TransactionRecorder recorder,
        IRegistryStore registry,
        IFileSystem fs,
        AuraPaths paths,
        ThemeCatalogService catalog,
        AuraThemeManifest manifest,
        ThemeApplyOptions options)
    {
        if (options.DisableAllSounds || !manifest.Preferences.EnableSounds)
        {
            foreach (string eventKey in EventKeys(registry))
            {
                var current = registry.Read("HKCU", $@"{eventKey}\.Current", "");
                if (current.Value is string s && s.Length > 0)
                {
                    recorder.WriteRegistry("HKCU", $@"{eventKey}\.Current", "", "", current.ValueKind);
                }
            }
            recorder.WriteRegistry("HKCU", SchemesRootKey, "", ".None", "String");
            return ".None";
        }

        string relManifest = string.IsNullOrWhiteSpace(manifest.Assets.SoundPackManifest)
            ? "sounds/soundpack.json"
            : manifest.Assets.SoundPackManifest;

        SoundPackManifest? soundPack = catalog.LoadSoundPackManifest(relManifest);
        if (soundPack == null || soundPack.Events.Count == 0)
        {
            recorder.AddWarning($"Sound pack manifest '{relManifest}' was not found; skipped sound scheme.");
            return ".Default";
        }

        string manifestFullPath = catalog.ResolveAssetPath(relManifest);
        string soundSrcDir = Path.GetDirectoryName(manifestFullPath) ?? Path.Combine(catalog.AssetsRoot, "sounds");
        fs.CreateDirectory(paths.InstalledSoundsDir);

        string schemeName = string.IsNullOrWhiteSpace(soundPack.SchemeName) ? "ZeroAura" : soundPack.SchemeName;
        string displayName = string.IsNullOrWhiteSpace(soundPack.DisplayName) ? "Zero Aura" : soundPack.DisplayName;

        UnmuteEvents(recorder, registry);
        recorder.WriteRegistry("HKCU", $@"{SchemeNamesKey}\{schemeName}", "", displayName, "String");
        recorder.WriteRegistry("HKCU", SchemesRootKey, "", schemeName, "String");

        foreach (var ev in soundPack.Events)
        {
            string srcWav = Path.Combine(soundSrcDir, ev.FileName);
            if (!fs.FileExists(srcWav))
            {
                recorder.AddWarning($"Sound file missing: '{ev.FileName}'; skipped event '{ev.WindowsEvent}'.");
                continue;
            }

            string destWav = Path.Combine(paths.InstalledSoundsDir, ev.FileName);
            recorder.StageFile(srcWav, destWav);

            recorder.WriteRegistry("HKCU", $@"{DefaultAppsKey}\{ev.WindowsEvent}\{schemeName}", "", destWav, "String");
            recorder.WriteRegistry("HKCU", $@"{DefaultAppsKey}\{ev.WindowsEvent}\.Current", "", destWav, "String");
        }

        // Also map core Windows alert aliases so common chimes feel unified
        foreach (var alias in AliasEvents)
        {
            string destWav = Path.Combine(paths.InstalledSoundsDir, alias.FileName);
            if (!fs.FileExists(destWav)) continue;
            recorder.WriteRegistry("HKCU", $@"{DefaultAppsKey}\{alias.EventName}\{schemeName}", "", destWav, "String");
            recorder.WriteRegistry("HKCU", $@"{DefaultAppsKey}\{alias.EventName}\.Current", "", destWav, "String");
        }

        return schemeName;
    }

    private static IEnumerable<string> EventKeys(IRegistryStore registry) =>
        registry.GetSubKeyNames("HKCU", AppsKey).SelectMany(app =>
            registry.GetSubKeyNames("HKCU", $@"{AppsKey}\{app}").Select(ev => $@"{AppsKey}\{app}\{ev}"));

    /// <summary>Muting blanks every event, so leaving the muted scheme must give the Windows sounds back.</summary>
    private static void UnmuteEvents(TransactionRecorder recorder, IRegistryStore registry)
    {
        if (registry.Read("HKCU", SchemesRootKey, "").Value as string != ".None") return;
        foreach (string eventKey in EventKeys(registry))
        {
            var stock = registry.Read("HKCU", $@"{eventKey}\.Default", "");
            if (stock.Value is string s && s.Length > 0 &&
                string.IsNullOrEmpty(registry.Read("HKCU", $@"{eventKey}\.Current", "").Value as string))
            {
                recorder.WriteRegistry("HKCU", $@"{eventKey}\.Current", "", s, stock.ValueKind);
            }
        }
    }

    public static void RestoreWindowsDefaultScheme(TransactionRecorder recorder, IRegistryStore registry)
    {
        UnmuteEvents(recorder, registry);
        recorder.WriteRegistry("HKCU", SchemesRootKey, "", ".Default", "String");
        string[] events =
        {
            "WindowsLogon", "Notification.Default", "SystemHand", "Notification.Reminder",
            "DeviceConnect", "DeviceDisconnect", "SystemAsterisk", "SystemExclamation", "Notification.IM"
        };
        foreach (string ev in events)
        {
            string defaultKey = $@"{DefaultAppsKey}\{ev}\.Default";
            var defVal = registry.Read("HKCU", defaultKey, "");
            if (defVal.Exists && defVal.Value is string s)
            {
                recorder.WriteRegistry("HKCU", $@"{DefaultAppsKey}\{ev}\.Current", "", s, defVal.ValueKind);
            }
            else
            {
                var cur = registry.Read("HKCU", $@"{DefaultAppsKey}\{ev}\.Current", "");
                if (cur.Exists && cur.Value is string cs && cs.IndexOf(@"ZeroAura\Installed\Sounds", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    recorder.DeleteRegistryValue("HKCU", $@"{DefaultAppsKey}\{ev}\.Current", "");
                }
            }
        }
    }
}
