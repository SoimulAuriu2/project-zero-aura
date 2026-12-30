using System.Text;
using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Abstractions;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.ThemeEngine.Appliers;

/// <summary>
/// Manages icon mode harmoniously across Zero Aura, Project Zero (Titanium-Slate), and stock Windows:
/// - ZeroAura: stages Originals, applies optional live HSL anodized tint, strips Zone.Identifier ADS,
///   writes per-user HKCU CLSIDs, ProgIDs, desktop.ini, AND (when running elevated) global HKLM Shell Icons.
/// - Mixed: Explorer shell/folder CLSIDs and user folder desktop.ini only (keeps default file-type icons).
/// - ProjectZeroSync: leaves Project Zero icons untouched and records ownership marker.
/// - WindowsDefault: removes ONLY Zero Aura-owned icon entries (never clobbers Project Zero or user overrides).
/// </summary>
public static class IconPackApplier
{
    private const string OwnedPathToken = @"ZeroAura\Installed\Icons";
    public const string ShellIconsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";
    public const string ExplorerKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer";

    private static readonly (string Clsid, string ValueName, string IcoFile)[] ClsidMap =
    {
        ("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "", "this-pc.ico"),
        ("{59031A47-3F72-44A7-89C5-5595FE6B30EE}", "", "user-folder.ico"),
        ("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", "", "network.ico"),
        ("{645FF040-5081-101B-9F08-00AA002F954E}", "", "recycle-empty.ico"),
        ("{645FF040-5081-101B-9F08-00AA002F954E}", "empty", "recycle-empty.ico"),
        ("{645FF040-5081-101B-9F08-00AA002F954E}", "full", "recycle-full.ico"),
        ("{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", "", "control-panel.ico"),
        ("{26EE0668-A00A-44D7-9371-BEB064C98683}", "", "settings.ico"),
        ("{ED7BA470-8E54-465E-825C-99712043E01C}", "", "control-panel.ico"),
        ("{f874310e-b6b7-47dc-bc84-b9e6b38f5903}", "", "home.ico"),
        ("{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}", "", "gallery.ico"),
        ("{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}", "", "folder-desktop.ico"),
        ("{d3162b92-9365-467a-956b-92703aca08af}", "", "folder-documents.ico"),
        ("{A8CDFF1C-4878-43be-B5FD-F8091C1C60D0}", "", "folder-documents.ico"),
        ("{088e3905-0323-4b02-9826-5d99428e115f}", "", "folder-downloads.ico"),
        ("{374DE290-123F-4565-9164-39C4925E467B}", "", "folder-downloads.ico"),
        ("{24ad3ad4-a569-4530-98e1-ab02f941dfa4}", "", "folder-pictures.ico"),
        ("{3ADD1653-EB32-4cb0-BBD7-DFA0ABB5ACCA}", "", "folder-pictures.ico"),
        ("{3dfdf296-dbec-4fb4-81d1-6a3438bcf4de}", "", "folder-music.ico"),
        ("{1CF1260C-4DD0-4ebb-811F-33C572699FDE}", "", "folder-music.ico"),
        ("{f86fa3ab-70d2-4fc7-9c99-fcbf05467f3a}", "", "folder-videos.ico"),
        ("{A0953C92-50DC-43bf-BE83-3742FED03C9C}", "", "folder-videos.ico"),
        ("{1777F761-68AD-4D8A-87BD-30B759FA33DD}", "", "folder-favorites.ico"),
        ("{BFB9D5E0-C6A9-404C-B2B2-AE6DB6AF4968}", "", "folder-favorites.ico")
    };

    private static readonly (string Key, string Ico)[] ShellIconsMap =
    {
        ("0", "file-generic.ico"), ("1", "file-text.ico"), ("3", "folder.ico"),
        ("4", "folder-open.ico"), ("5", "folder-open.ico"), ("7", "drive-usb.ico"),
        ("8", "drive-fixed.ico"), ("9", "drive-network.ico"), ("10", "drive-network.ico"),
        ("11", "drive-fixed.ico"), ("16", "printer.ico"), ("17", "this-pc.ico"),
        ("18", "network.ico"), ("21", "control-panel.ico"), ("29", "shortcut-overlay.ico"),
        ("31", "recycle-empty.ico"), ("32", "recycle-full.ico"), ("77", "uac-shield.ico"),
        ("106", "settings.ico"), ("107", "drive-os.ico"), ("179", "folder-favorites.ico")
    };

    private static readonly (string ProgId, string IcoFile)[] FolderProgIdMap =
    {
        ("Folder", "folder.ico"), ("Directory", "folder.ico"), ("Drive", "drive-fixed.ico")
    };

    private static readonly (string ProgId, string IcoFile)[] FileProgIdMap =
    {
        ("ms-settings", "settings.ico"), ("txtfile", "file-text.ico"), ("rtffile", "file-text.ico"),
        ("inifile", "file-text.ico"), ("CompressedFolder", "file-archive.ico"), ("CABFolder", "file-archive.ico"),
        ("batfile", "file-code.ico"), ("cmdfile", "file-code.ico"), ("jsonfile", "file-code.ico"),
        ("xmlfile", "file-code.ico"), ("Microsoft.PowerShellScript.1", "file-code.ico"),
        ("jpegfile", "file-image.ico"), ("pngfile", "file-image.ico"), ("giffile", "file-image.ico"),
        ("WMP11.AssocFile.MP3", "file-audio.ico"), ("WMP11.AssocFile.WAV", "file-audio.ico"), ("WMP11.AssocFile.FLAC", "file-audio.ico"),
        ("WMP11.AssocFile.MP4", "file-video.ico"), ("WMP11.AssocFile.MKV", "file-video.ico"), ("MSEdgePDF", "file-pdf.ico")
    };

    private static readonly (string ProgId, string IcoFile)[] ProgIdMap =
        FolderProgIdMap.Concat(FileProgIdMap).ToArray();

    public static AuraIconMode ResolveIconMode(AuraThemeManifest manifest, ThemeApplyOptions options)
    {
        if (options.IconModeOverride.HasValue) return options.IconModeOverride.Value;
        if (Enum.TryParse<AuraIconMode>(manifest.Preferences.IconMode, ignoreCase: true, out var parsed)) return parsed;
        return AuraIconMode.ZeroAura;
    }

    public static void Apply(
        TransactionRecorder recorder,
        IRegistryStore registry,
        IFileSystem fs,
        IShellNotifier shell,
        AuraPaths paths,
        ThemeCatalogService catalog,
        AuraThemeManifest manifest,
        ThemeApplyOptions options,
        out AuraIconMode appliedMode)
    {
        appliedMode = ResolveIconMode(manifest, options);

        if (appliedMode == AuraIconMode.ProjectZeroSync)
        {
            recorder.WriteRegistry("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.ActiveIconOwnerValue, "ProjectZero", "String");
            return;
        }

        if (appliedMode == AuraIconMode.WindowsDefault)
        {
            RemoveOwnedOverrides(recorder, registry);
            CleanOwnedUserFolderDesktopIni(recorder, fs, shell, paths);
            recorder.WriteRegistry("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.ActiveIconOwnerValue, "WindowsDefault", "String");
            return;
        }

        string sourceDir = catalog.ResolveAssetPath(manifest.Assets.IconPackDirectory);
        if (string.IsNullOrWhiteSpace(sourceDir) || !fs.DirectoryExists(sourceDir))
        {
            recorder.AddWarning($"Icon pack directory '{manifest.Assets.IconPackDirectory}' not found; skipped icon apply.");
            return;
        }

        string packFolderName = Path.GetFileName(sourceDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(packFolderName)) packFolderName = "aura-default";

        string targetIconsDir = Path.Combine(paths.InstalledIconsDir, packFolderName);
        string originalsDir = Path.Combine(targetIconsDir, "Originals");
        fs.CreateDirectory(targetIconsDir);
        fs.CreateDirectory(originalsDir);

        string? tintHex = options.IconTintHexOverride;
        bool shouldTint = !string.IsNullOrWhiteSpace(tintHex) &&
                          !string.Equals(tintHex!.Trim(), "Default", StringComparison.OrdinalIgnoreCase);

        foreach (string icoFile in fs.EnumerateFiles(sourceDir, "*.ico", recursive: false))
        {
            string fileName = Path.GetFileName(icoFile);
            string origDest = Path.Combine(originalsDir, fileName);
            string dest = Path.Combine(targetIconsDir, fileName);

            recorder.StageFile(icoFile, origDest);
            shell.DeleteZoneIdentifier(origDest);

            if (shouldTint)
            {
                byte[] raw = fs.ReadAllBytes(icoFile);
                byte[] tinted = IconTintApplier.TintIcoBytes(raw, tintHex);
                recorder.WriteManagedBinaryFile(dest, tinted);
            }
            else
            {
                recorder.StageFile(icoFile, dest);
            }
            shell.DeleteZoneIdentifier(dest);
        }

        foreach (string root in new[]
        {
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID",
            @"Software\Classes\CLSID"
        })
        {
            foreach (var entry in ClsidMap)
            {
                string icoPath = Path.Combine(targetIconsDir, entry.IcoFile);
                if (!fs.FileExists(icoPath)) continue;
                recorder.WriteRegistry("HKCU", $@"{root}\{entry.Clsid}\DefaultIcon", entry.ValueName, icoPath + ",0", "ExpandString");
            }
        }

        // Both ZeroAura and Mixed theme standard Folder/Directory/Drive ProgIds so Explorer folders always update.
        foreach (var prog in FolderProgIdMap)
        {
            string icoPath = Path.Combine(targetIconsDir, prog.IcoFile);
            if (!fs.FileExists(icoPath)) continue;
            recorder.WriteRegistry("HKCU", $@"Software\Classes\{prog.ProgId}\DefaultIcon", "", icoPath + ",0", "String");
        }

        if (appliedMode == AuraIconMode.ZeroAura)
        {
            foreach (var prog in FileProgIdMap)
            {
                string icoPath = Path.Combine(targetIconsDir, prog.IcoFile);
                if (!fs.FileExists(icoPath)) continue;
                recorder.WriteRegistry("HKCU", $@"Software\Classes\{prog.ProgId}\DefaultIcon", "", icoPath + ",0", "String");
            }
        }
        else
        {
            RemoveOwnedFileProgIdOverrides(recorder, registry);
        }

        // Write global Explorer Shell Icons when elevated so standard Explorer folders & drives update too
        if (shell.IsProcessElevated() && registry.CanWriteHive("HKLM"))
        {
            recorder.WriteRegistry("HKLM", ExplorerKey, "Max Cached Icons", "4096", "String");
            foreach (var kv in ShellIconsMap)
            {
                string icoPath = Path.Combine(targetIconsDir, kv.Ico);
                if (!fs.FileExists(icoPath)) continue;
                recorder.WriteRegistry("HKLM", ShellIconsKey, kv.Key, icoPath + ",0", "String");
            }
        }

        ApplyUserFolderDesktopIni(recorder, fs, shell, paths, targetIconsDir);

        string ownerLabel = appliedMode == AuraIconMode.Mixed ? "Mixed" : "ZeroAura";
        recorder.WriteRegistry("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.ActiveIconOwnerValue, ownerLabel, "String");
    }

    public static void RemoveOwnedOverrides(TransactionRecorder recorder, IRegistryStore registry)
    {
        foreach (string root in new[]
        {
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID",
            @"Software\Classes\CLSID"
        })
        {
            foreach (var entry in ClsidMap)
            {
                string keyPath = $@"{root}\{entry.Clsid}\DefaultIcon";
                var rec = registry.Read("HKCU", keyPath, entry.ValueName);
                if (rec.Exists && rec.Value is string s && s.IndexOf(OwnedPathToken, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    recorder.DeleteRegistryValue("HKCU", keyPath, entry.ValueName);
                }
            }
        }

        RemoveOwnedProgIdOverrides(recorder, registry);

        if (registry.CanWriteHive("HKLM"))
        {
            foreach (var kv in ShellIconsMap)
            {
                var rec = registry.Read("HKLM", ShellIconsKey, kv.Key);
                if (rec.Exists && rec.Value is string s && s.IndexOf(OwnedPathToken, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    recorder.DeleteRegistryValue("HKLM", ShellIconsKey, kv.Key);
                }
            }
        }
    }

    /// <summary>True while system-wide Shell Icons entries still point at ZERO AURA icon files.</summary>
    public static bool HasOwnedShellIcons(IRegistryStore registry) =>
        ShellIconsMap.Any(kv => registry.Read("HKLM", ShellIconsKey, kv.Key).Value is string s &&
                                s.IndexOf(OwnedPathToken, StringComparison.OrdinalIgnoreCase) >= 0);

    private static void RemoveOwnedProgIdOverrides(TransactionRecorder recorder, IRegistryStore registry)
    {
        foreach (var prog in ProgIdMap)
        {
            string keyPath = $@"Software\Classes\{prog.ProgId}\DefaultIcon";
            var rec = registry.Read("HKCU", keyPath, "");
            if (rec.Exists && rec.Value is string s && s.IndexOf(OwnedPathToken, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                recorder.DeleteRegistryValue("HKCU", keyPath, "");
            }
        }
    }

    private static void RemoveOwnedFileProgIdOverrides(TransactionRecorder recorder, IRegistryStore registry)
    {
        foreach (var prog in FileProgIdMap)
        {
            string keyPath = $@"Software\Classes\{prog.ProgId}\DefaultIcon";
            var rec = registry.Read("HKCU", keyPath, "");
            if (rec.Exists && rec.Value is string s && s.IndexOf(OwnedPathToken, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                recorder.DeleteRegistryValue("HKCU", keyPath, "");
            }
        }
    }

    // Icons someone else had set, kept so that clearing ours puts them back.
    private const string ShellIconsBackupKey = @"SOFTWARE\ZeroAura\ShellIconsBackup";

    /// <summary>
    /// Writes HKLM Shell Icons (folder.ico, folder-open.ico, drives, overlays) when invoked elevated.
    /// Safe no-op if the directory does not exist. Errors reach the caller.
    /// </summary>
    public static void ApplyShellIconsHklmDirect(string targetIconsDir, Microsoft.Win32.RegistryKey? root = null)
    {
        if (string.IsNullOrWhiteSpace(targetIconsDir) || !Directory.Exists(targetIconsDir)) return;
        root ??= Microsoft.Win32.Registry.LocalMachine;
        using var exp = root.CreateSubKey(ExplorerKey, writable: true);
        exp.SetValue("Max Cached Icons", "4096", Microsoft.Win32.RegistryValueKind.String);

        using var key = root.CreateSubKey(ShellIconsKey, writable: true);
        using var backup = root.CreateSubKey(ShellIconsBackupKey, writable: true);
        foreach (var kv in ShellIconsMap)
        {
            string icoPath = Path.Combine(targetIconsDir, kv.Ico);
            if (!File.Exists(icoPath)) continue;
            if (key.GetValue(kv.Key, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) is string old
                && old.IndexOf(OwnedPathToken, StringComparison.OrdinalIgnoreCase) < 0)
            {
                backup.SetValue(kv.Key, old, key.GetValueKind(kv.Key));
            }
            key.SetValue(kv.Key, icoPath + ",0", Microsoft.Win32.RegistryValueKind.String);
        }
    }

    /// <summary>
    /// Removes ONLY ZERO AURA-owned entries from HKLM Shell Icons when invoked elevated.
    /// </summary>
    public static void ClearOwnedShellIconsHklmDirect(Microsoft.Win32.RegistryKey? root = null)
    {
        root ??= Microsoft.Win32.Registry.LocalMachine;
        using var key = root.OpenSubKey(ShellIconsKey, writable: true);
        if (key == null) return;
        using var backup = root.OpenSubKey(ShellIconsBackupKey, writable: true);
        foreach (var kv in ShellIconsMap)
        {
            if (key.GetValue(kv.Key) is not string s || s.IndexOf(OwnedPathToken, StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (backup?.GetValue(kv.Key, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) is string old)
            {
                key.SetValue(kv.Key, old, backup.GetValueKind(kv.Key));
                backup.DeleteValue(kv.Key);
            }
            else key.DeleteValue(kv.Key, throwOnMissingValue: false);
        }
    }

    private static (string Path, string Ico, int ResId)[] UserFolders(IFileSystem fs)
    {
        string userProfile = fs.GetUserProfilePath();
        return new (string Path, string Ico, int ResId)[]
        {
            (fs.GetSpecialFolderPath(Environment.SpecialFolder.DesktopDirectory), "folder-desktop.ico", -21769),
            (fs.GetSpecialFolderPath(Environment.SpecialFolder.MyDocuments), "folder-documents.ico", -21770),
            (string.IsNullOrWhiteSpace(userProfile) ? string.Empty : Path.Combine(userProfile, "Downloads"), "folder-downloads.ico", -21798),
            (fs.GetSpecialFolderPath(Environment.SpecialFolder.MyPictures), "folder-pictures.ico", -21779),
            (fs.GetSpecialFolderPath(Environment.SpecialFolder.MyMusic), "folder-music.ico", -21790),
            (fs.GetSpecialFolderPath(Environment.SpecialFolder.MyVideos), "folder-videos.ico", -21791),
            (fs.GetSpecialFolderPath(Environment.SpecialFolder.Favorites), "folder-favorites.ico", -21796)
        };
    }

    // Outside Installed, so Reset does not delete the originals.
    private static string OriginalIniPath(AuraPaths paths, string ico) =>
        Path.Combine(paths.DataRoot, "OriginalDesktopIni", Path.ChangeExtension(ico, ".ini"));

    private static string DecodeIni(byte[] raw)
    {
        bool isUtf16Le = raw.Length >= 2 &&
            ((raw[0] == 0xFF && raw[1] == 0xFE) || (raw.Length >= 4 && raw[1] == 0 && raw[3] == 0));
        bool isUtf8 = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
        Encoding enc = isUtf16Le ? Encoding.Unicode : isUtf8 ? Encoding.UTF8 : Encoding.Default;
        return enc.GetString(raw).TrimStart('\uFEFF');
    }

    private static int FindIconLine(IReadOnlyList<string> lines, out int header)
    {
        header = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i].Trim();
            if (header < 0)
            {
                if (line.Equals("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase)) header = i;
            }
            else if (line.StartsWith("[", StringComparison.Ordinal)) return -1;
            else if (line.Split('=')[0].Trim().Equals("IconResource", StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    private static string? GetIconLine(string ini)
    {
        string[] lines = ini.Replace("\r\n", "\n").Split('\n');
        int icon = FindIconLine(lines, out _);
        return icon < 0 ? null : lines[icon];
    }

    /// <summary>Replaces, adds or (null) removes only the folder icon line; every other line stays as it is.</summary>
    private static string SetIconLine(string ini, string? iconLine)
    {
        var lines = ini.Replace("\r\n", "\n").Split('\n').ToList();
        int icon = FindIconLine(lines, out int header);
        if (icon >= 0) lines.RemoveAt(icon);
        if (iconLine != null)
        {
            if (header < 0)
            {
                header = 0;
                lines.Insert(0, "[.ShellClassInfo]");
            }
            lines.Insert(icon >= 0 ? icon : header + 1, iconLine);
        }
        return string.Join("\r\n", lines);
    }

    private static bool IsOwned(string? iconLine) =>
        iconLine != null && iconLine.IndexOf(OwnedPathToken, StringComparison.OrdinalIgnoreCase) >= 0;

    public static void CleanOwnedUserFolderDesktopIni(
        TransactionRecorder recorder,
        IFileSystem fs,
        IShellNotifier shell,
        AuraPaths paths)
    {
        foreach (var folder in UserFolders(fs))
        {
            if (string.IsNullOrWhiteSpace(folder.Path) || !fs.DirectoryExists(folder.Path)) continue;
            string iniPath = Path.Combine(folder.Path, "desktop.ini");
            if (!fs.FileExists(iniPath)) continue;

            try
            {
                string content = DecodeIni(fs.ReadAllBytes(iniPath));
                string? ownedLine = GetIconLine(content);
                if (!IsOwned(ownedLine)) continue;

                string originalPath = OriginalIniPath(paths, folder.Ico);
                byte[]? originalRaw = fs.FileExists(originalPath) ? fs.ReadAllBytes(originalPath) : null;
                string? original = originalRaw == null ? null : DecodeIni(originalRaw);
                if (original != null && SetIconLine(original, ownedLine) == SetIconLine(content, ownedLine))
                {
                    recorder.WriteManagedBinaryFile(iniPath, originalRaw!);
                }
                else
                {
                    // The user changed other lines since, so put back only the icon line.
                    recorder.WriteManagedTextFile(iniPath, SetIconLine(content, original == null ? null : GetIconLine(original)), Encoding.Unicode);
                }
                try
                {
                    fs.SetFileAttributes(iniPath, FileAttributes.Hidden | FileAttributes.System);
                    shell.MakeSystemFolder(folder.Path);
                }
                catch { }
            }
            catch
            {
                // Non-fatal desktop.ini cleanup
            }
        }
    }

    private static void ApplyUserFolderDesktopIni(
        TransactionRecorder recorder,
        IFileSystem fs,
        IShellNotifier shell,
        AuraPaths paths,
        string targetIconsDir)
    {
        foreach (var folder in UserFolders(fs))
        {
            if (string.IsNullOrWhiteSpace(folder.Path) || !fs.DirectoryExists(folder.Path)) continue;
            string icoPath = Path.Combine(targetIconsDir, folder.Ico);
            if (!fs.FileExists(icoPath)) continue;

            string iniPath = Path.Combine(folder.Path, "desktop.ini");
            string iconLine = $"IconResource={icoPath},0";
            string content;
            try
            {
                string originalPath = OriginalIniPath(paths, folder.Ico);
                if (fs.FileExists(iniPath))
                {
                    byte[] raw = fs.ReadAllBytes(iniPath);
                    string existing = DecodeIni(raw);
                    if (!IsOwned(GetIconLine(existing)))
                    {
                        fs.CreateDirectory(Path.GetDirectoryName(originalPath)!);
                        fs.WriteAllBytes(originalPath, raw);
                    }
                    content = SetIconLine(existing, iconLine);
                }
                else
                {
                    if (fs.FileExists(originalPath)) fs.DeleteFile(originalPath);
                    content =
                        $"[.ShellClassInfo]{Environment.NewLine}" +
                        $"LocalizedResourceName=@%SystemRoot%\\system32\\shell32.dll,{folder.ResId}{Environment.NewLine}" +
                        $"{iconLine}{Environment.NewLine}";
                }
            }
            catch (Exception ex)
            {
                recorder.AddWarning($"Skipped the icon for '{folder.Path}' because its desktop.ini could not be saved first: {ex.Message}");
                continue;
            }

            recorder.WriteManagedTextFile(iniPath, content, Encoding.Unicode);
            try
            {
                fs.SetFileAttributes(iniPath, FileAttributes.Hidden | FileAttributes.System);
                shell.MakeSystemFolder(folder.Path);
                fs.SetDirectoryReadOnly(folder.Path, true);
            }
            catch { }
        }
    }
}
