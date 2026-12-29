using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Abstractions;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.ThemeEngine.Appliers;

public static class WallpaperApplier
{
    public const string DesktopKey = @"Control Panel\Desktop";
    public const string PersonalizationCspKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\PersonalizationCSP";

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
        string sourcePath = ResolveWallpaperSource(fs, catalog, manifest, options);
        if (string.IsNullOrWhiteSpace(sourcePath) || !fs.FileExists(sourcePath))
        {
            throw new FileNotFoundException($"Wallpaper file could not be found: '{sourcePath}'.");
        }

        string ext = Path.GetExtension(sourcePath);
        if (string.IsNullOrWhiteSpace(ext))
        {
            ext = ".png";
        }

        fs.CreateDirectory(paths.InstalledWallpapersDir);
        // One file per image: Restore needs the previous wallpaper to still be on disk.
        string sha = fs.ComputeSha256(sourcePath);
        string destPath = Path.Combine(paths.InstalledWallpapersDir, $"{manifest.Id}-wallpaper-{sha.Substring(0, 16).ToLowerInvariant()}{ext}");
        if (!fs.FileExists(destPath) || !string.Equals(fs.ComputeSha256(destPath), sha, StringComparison.OrdinalIgnoreCase))
        {
            recorder.StageFile(sourcePath, destPath);
        }

        recorder.WriteRegistry("HKCU", DesktopKey, "WallpaperStyle", "10", "String");
        recorder.WriteRegistry("HKCU", DesktopKey, "TileWallpaper", "0", "String");
        recorder.WriteRegistry("HKCU", DesktopKey, "WallPaper", destPath, "String");

        // Clear stale TranscodedWallpaper cache so Windows picks up the new file immediately
        try
        {
            string appData = fs.GetSpecialFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrWhiteSpace(appData))
            {
                string transcoded = Path.Combine(appData, @"Microsoft\Windows\Themes\TranscodedWallpaper");
                if (fs.FileExists(transcoded))
                {
                    fs.DeleteFile(transcoded);
                }
            }
        }
        catch
        {
            // Non-fatal cache clear
        }

        if (!shell.SetDesktopWallpaper(destPath))
        {
            recorder.AddWarning($"SystemParametersInfo reported false while setting wallpaper '{destPath}'.");
        }

        if (options.ApplyLockScreen)
        {
            ApplyLockScreen(recorder, registry, fs, shell, paths, catalog, manifest);
        }

        return destPath;
    }

    private static void ApplyLockScreen(
        TransactionRecorder recorder,
        IRegistryStore registry,
        IFileSystem fs,
        IShellNotifier shell,
        AuraPaths paths,
        ThemeCatalogService catalog,
        AuraThemeManifest manifest)
    {
        if (!shell.IsProcessElevated() || !registry.CanWriteHive("HKLM"))
        {
            recorder.AddWarning("Lock screen branding requires Administrator permission (PersonalizationCSP under HKLM). Desktop theme applied without modifying the lock screen.");
            return;
        }

        string lockSrc = catalog.ResolveAssetPath(manifest.Assets.LockScreenWallpaper);
        if (string.IsNullOrWhiteSpace(lockSrc) || !fs.FileExists(lockSrc))
        {
            recorder.AddWarning($"Lock screen asset '{manifest.Assets.LockScreenWallpaper}' not found; skipped lock screen branding.");
            return;
        }

        string ext = Path.GetExtension(lockSrc);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".png";
        fs.CreateDirectory(paths.SharedLockScreenDir);
        string lockDest = Path.Combine(paths.SharedLockScreenDir, $"{manifest.Id}-lockscreen{ext}");
        recorder.StageFile(lockSrc, lockDest);

        recorder.WriteRegistry("HKLM", PersonalizationCspKey, "LockScreenImagePath", lockDest, "String");
        recorder.WriteRegistry("HKLM", PersonalizationCspKey, "LockScreenImageUrl", lockDest, "String");
        recorder.WriteRegistry("HKLM", PersonalizationCspKey, "LockScreenImageStatus", 1, "DWord");

        string edition = shell.GetWindowsEdition() ?? string.Empty;
        if (edition.IndexOf("Core", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            recorder.AddWarning("Windows 11 Home (Core) may ignore PersonalizationCSP lock screen keys; verify on your lock screen settings if unchanged.");
        }
    }

    public static string ResolveWallpaperSource(
        IFileSystem fs,
        ThemeCatalogService catalog,
        AuraThemeManifest manifest,
        ThemeApplyOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.WallpaperPathOverride))
        {
            return options.WallpaperPathOverride!;
        }

        string rel = options.UseLaptopWallpaper && !string.IsNullOrWhiteSpace(manifest.Assets.DesktopWallpaperLaptop)
            ? manifest.Assets.DesktopWallpaperLaptop
            : manifest.Assets.DesktopWallpaper4K;

        string resolved = catalog.ResolveAssetPath(rel);
        if (!string.IsNullOrWhiteSpace(resolved) && fs.FileExists(resolved))
        {
            return resolved;
        }

        return catalog.ResolveAssetPath(manifest.Assets.DesktopWallpaperLaptop);
    }
}
