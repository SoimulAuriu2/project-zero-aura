using ZeroAura.Core.Models;
using ZeroAura.Tests.Fakes;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.Tests;

public sealed class ProjectZeroHarmonyTests
{
    [Fact]
    public void SyncService_DetectsProjectZeroControlIconsAndTaskWithoutModifyingAnything()
    {
        var reg = new FakeRegistryStore { AllowHklmWrites = true };
        using var fs = new IsolatedTestFileSystem();
        var shell = new FakeShellNotifier();
        var paths = new AuraPaths(fs.DataRoot, fs.SharedLockScreenDir, fs.ProjectZeroInstallDir, fs.ProjectZeroIconsDir);

        fs.WriteAllText(Path.Combine(fs.ProjectZeroInstallDir, "ProjectZeroControl.exe"), "mz");
        fs.WriteAllText(Path.Combine(fs.ProjectZeroInstallDir, "version.json"), "{\"version\":\"1.5.9\",\"iconPack\":\"ProjectZeroMinimal\",\"iconTintHex\":\"#8B5CF6\"}");
        fs.WriteAllText(Path.Combine(fs.ProjectZeroIconsDir, "folder.ico"), "ico");
        reg.Write("HKLM", @"SOFTWARE\ProjectZero", "InstalledVersion", "1.5.9", "String");
        reg.Write("HKCU", @"Software\Classes\Folder\DefaultIcon", "", @"C:\Windows\Web\ProjectZero\Icons\folder.ico,0", "String");
        reg.Write("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme", 0, "DWord");
        shell.ScheduledTasks.Add("ProjectZeroIconSync");

        var sync = new ProjectZeroSyncService(reg, fs, shell, paths);
        var status = sync.InspectHarmonyStatus();

        Assert.True(status.IsProjectZeroInstalled);
        Assert.Equal("1.5.9", status.ProjectZeroVersion);
        Assert.True(status.HasProjectZeroIcons);
        Assert.True(status.IsProjectZeroIconSyncTaskInstalled);
        Assert.Equal("#8B5CF6", status.ProjectZeroIconTintHex);
        Assert.Equal("ProjectZero", status.ActiveIconOwner);
        Assert.True(status.IsDarkMode);
    }

    [Fact]
    public void ApplyWithProjectZeroSync_PreservesProjectZeroIconsAndPrivacyPolicies()
    {
        var reg = new FakeRegistryStore { AllowHklmWrites = true };
        using var fs = new IsolatedTestFileSystem();
        var shell = new FakeShellNotifier();
        var paths = new AuraPaths(fs.DataRoot, fs.SharedLockScreenDir, fs.ProjectZeroInstallDir, fs.ProjectZeroIconsDir);
        string assetsRoot = ThemeManifestValidationTests.GetAssetsRoot();
        var catalog = new ThemeCatalogService(fs, assetsRoot, paths);
        var snapshots = new SnapshotRepository(fs, paths);
        var logger = new AuraDiagnosticsLogger(fs, paths);
        var manager = new ThemeTransactionManager(reg, fs, shell, paths, catalog, snapshots, logger);

        // Seed Project Zero icon + privacy policy
        string pzFolderIcon = @"C:\Windows\Web\ProjectZero\Icons\folder.ico,0";
        reg.Write("HKCU", @"Software\Classes\Folder\DefaultIcon", "", pzFolderIcon, "String");
        reg.Write("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1, "DWord");

        var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;
        var res = manager.ApplyTheme(theme, new ThemeApplyOptions { IconModeOverride = AuraIconMode.ProjectZeroSync });

        Assert.True(res.Succeeded);
        // Wallpaper & theme applied, Project Zero icons & privacy policies completely preserved!
        Assert.Equal(pzFolderIcon, reg.Read("HKCU", @"Software\Classes\Folder\DefaultIcon", "").Value);
        Assert.Equal(1, reg.Read("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry").Value);
        Assert.Equal("ProjectZero", reg.Read("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.ActiveIconOwnerValue).Value);
        Assert.False(fs.DirectoryExists(Path.Combine(paths.InstalledIconsDir, "aura-default")));
    }

    [Fact]
    public void MixedIconMode_LeavesProjectZeroOrCustomProgIdsUntouched()
    {
        var reg = new FakeRegistryStore();
        using var fs = new IsolatedTestFileSystem();
        var shell = new FakeShellNotifier();
        var paths = new AuraPaths(fs.DataRoot, fs.SharedLockScreenDir, fs.ProjectZeroInstallDir, fs.ProjectZeroIconsDir);
        string assetsRoot = ThemeManifestValidationTests.GetAssetsRoot();
        var catalog = new ThemeCatalogService(fs, assetsRoot, paths);
        var snapshots = new SnapshotRepository(fs, paths);
        var logger = new AuraDiagnosticsLogger(fs, paths);
        var manager = new ThemeTransactionManager(reg, fs, shell, paths, catalog, snapshots, logger);

        const string customTxtIcon = @"C:\Tools\editor.ico,0";
        reg.Write("HKCU", @"Software\Classes\txtfile\DefaultIcon", "", customTxtIcon, "String");

        var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-light").Manifest;
        var res = manager.ApplyTheme(theme, new ThemeApplyOptions { IconModeOverride = AuraIconMode.Mixed });

        Assert.True(res.Succeeded);
        Assert.Equal(customTxtIcon, reg.Read("HKCU", @"Software\Classes\txtfile\DefaultIcon", "").Value);
        Assert.Equal("Mixed", reg.Read("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.ActiveIconOwnerValue).Value);
    }
}
