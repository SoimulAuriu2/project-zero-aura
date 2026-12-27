using ZeroAura.Core.Models;
using ZeroAura.Tests.Fakes;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.Tests;

public sealed class ThemeEngineRollbackAndRestoreTests
{
    private static (ThemeTransactionManager Manager, FakeRegistryStore Reg, IsolatedTestFileSystem Fs, FakeShellNotifier Shell, AuraPaths Paths, ThemeCatalogService Catalog) CreateHarness()
    {
        var reg = new FakeRegistryStore();
        var fs = new IsolatedTestFileSystem();
        var shell = new FakeShellNotifier();
        var paths = new AuraPaths(fs.DataRoot, fs.SharedLockScreenDir, fs.ProjectZeroInstallDir, fs.ProjectZeroIconsDir);
        string assetsRoot = ThemeManifestValidationTests.GetAssetsRoot();
        var catalog = new ThemeCatalogService(fs, assetsRoot, paths);
        var snapshots = new SnapshotRepository(fs, paths);
        var logger = new AuraDiagnosticsLogger(fs, paths);
        var manager = new ThemeTransactionManager(reg, fs, shell, paths, catalog, snapshots, logger);
        return (manager, reg, fs, shell, paths, catalog);
    }

    [Fact]
    public void SnapshotAndRestore_RevertsRegistryAndDesktopIniAndPreservesUserFiles()
    {
        var (manager, reg, fs, _, _, catalog) = CreateHarness();
        using (fs)
        {
            // Seed pre-existing Windows state + custom user desktop.ini + user document
            reg.Write("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme", 1, "DWord");
            reg.Write("HKCU", AppearanceApplier.PersonalizeKey, "SystemUsesLightTheme", 1, "DWord");
            reg.Write("HKCU", WallpaperApplier.DesktopKey, "WallPaper", @"C:\UserWallpapers\photo.jpg", "String");
            reg.Write("HKCU", SoundSchemeApplier.SchemesRootKey, "", ".Default", "String");

            string docsDir = fs.GetSpecialFolderPath(Environment.SpecialFolder.MyDocuments);
            string docsIni = Path.Combine(docsDir, "desktop.ini");
            byte[] originalIniBytes = System.Text.Encoding.UTF8.GetBytes("[.ShellClassInfo]\r\nInfoTip=My Custom Folder\r\n");
            fs.WriteAllBytes(docsIni, originalIniBytes);

            string userDoc = Path.Combine(docsDir, "important-notes.txt");
            fs.WriteAllText(userDoc, "Never delete user data.");

            var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;
            var applyRes = manager.ApplyTheme(theme);
            Assert.True(applyRes.Succeeded);
            Assert.Equal(0, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value);

            var restoreRes = manager.RestoreSnapshot(applyRes.SnapshotId);
            Assert.True(restoreRes.Succeeded, string.Join(" | ", restoreRes.Errors));
            Assert.Equal(1, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value);
            Assert.Equal(@"C:\UserWallpapers\photo.jpg", reg.Read("HKCU", WallpaperApplier.DesktopKey, "WallPaper").Value);
            Assert.Equal(".Default", reg.Read("HKCU", SoundSchemeApplier.SchemesRootKey, "").Value);
            Assert.Equal(originalIniBytes, fs.ReadAllBytes(docsIni));
            Assert.True(fs.FileExists(userDoc));
            Assert.Equal("Never delete user data.", fs.ReadAllText(userDoc));
        }
    }

    [Fact]
    public void MidApplyFailure_AutomaticallyRollsBackEarlierWrites()
    {
        var (manager, reg, fs, _, _, catalog) = CreateHarness();
        using (fs)
        {
            reg.Write("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme", 1, "DWord");
            reg.Write("HKCU", WallpaperApplier.DesktopKey, "WallPaper", @"C:\Stock\wall.jpg", "String");

            // Inject failure during icon apply step after appearance & wallpaper succeeded
            reg.FailOnWrite = (_, keyPath, _) => keyPath.Contains(@"Classes\CLSID", StringComparison.OrdinalIgnoreCase);

            var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;
            var result = manager.ApplyTheme(theme);

            Assert.False(result.Succeeded);
            Assert.True(result.RolledBack);
            Assert.Equal(1, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value);
            Assert.Equal(@"C:\Stock\wall.jpg", reg.Read("HKCU", WallpaperApplier.DesktopKey, "WallPaper").Value);
        }
    }

    [Fact]
    public void ResetToWindowsDefaults_CleansZeroAuraButPreservesProjectZeroAndUserFiles()
    {
        var (manager, reg, fs, shell, paths, catalog) = CreateHarness();
        using (fs)
        {
            string pzExe = Path.Combine(fs.ProjectZeroInstallDir, "ProjectZeroControl.exe");
            fs.WriteAllText(pzExe, "stub");
            string userFile = Path.Combine(fs.GetSpecialFolderPath(Environment.SpecialFolder.DesktopDirectory), "work.txt");
            fs.WriteAllText(userFile, "keep me");

            var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-lavender").Manifest;
            Assert.True(manager.ApplyTheme(theme, new ThemeApplyOptions { ApplyCursors = true, CursorSchemeOverride = "W11ConceptDark" }).Succeeded);

            var preState = manager.LoadUserState();
            preState.Widgets.Enabled = true;
            manager.SaveUserState(preState);

            var docsDir = fs.GetSpecialFolderPath(Environment.SpecialFolder.MyDocuments);
            var docsIni = Path.Combine(docsDir, "desktop.ini");
            var u16 = new System.Text.UnicodeEncoding(bigEndian: false, byteOrderMark: false);
            Assert.Contains(@"ZeroAura\Installed\Icons", u16.GetString(fs.ReadAllBytes(docsIni)), StringComparison.OrdinalIgnoreCase);

            var resetRes = manager.ResetToWindowsDefaults();
            Assert.True(resetRes.Succeeded);
            Assert.Equal(1, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value);
            Assert.Equal(".Default", reg.Read("HKCU", SoundSchemeApplier.SchemesRootKey, "").Value);
            Assert.Equal("WindowsDefault", reg.Read("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.ActiveIconOwnerValue).Value);
            Assert.Equal(0, reg.Read("HKCU", CursorApplier.CursorsKey, "Scheme Source").Value);
            Assert.Equal(1, reg.Read("HKCU", TaskbarPreferenceApplier.ExplorerAdvancedKey, "TaskbarAl").Value);
            Assert.Equal(2, reg.Read("HKCU", TaskbarPreferenceApplier.SearchKey, "SearchboxTaskbarMode").Value);
            Assert.Equal(AccentPaletteBuilder.TryHexToAbgrDword("#0078D4", out int stockAbgr) ? stockAbgr : 0, reg.Read("HKCU", AppearanceApplier.DwmKey, "AccentColor").Value);
            Assert.DoesNotContain(@"ZeroAura\Installed\Icons", u16.GetString(fs.ReadAllBytes(docsIni)), StringComparison.OrdinalIgnoreCase);
            Assert.False(manager.LoadUserState().Widgets.Enabled);
            Assert.Equal(true, shell.LastNativeTaskbarVisible);
            Assert.Equal("windows-default", manager.LoadUserState().ActiveThemeId);
            Assert.True(fs.FileExists(pzExe));
            Assert.True(fs.FileExists(userFile));
            Assert.Empty(fs.EnumerateFiles(paths.InstalledRootDir, "*", recursive: true));
        }
    }

    [Fact]
    public void RestoreSnapshot_PreservesUserModifiedFileOutsideManagedDir()
    {
        var (manager, reg, fs, _, _, _) = CreateHarness();
        using (fs)
        {
            string userDesktop = fs.GetSpecialFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string externalFile = Path.Combine(userDesktop, "custom-note.txt");
            var recorder = new TransactionRecorder(reg, fs, "snap-custom-file", "aura-dark", "test");
            recorder.WriteManagedTextFile(externalFile, "original content", System.Text.Encoding.UTF8);
            var snapshots = new SnapshotRepository(fs, new AuraPaths(fs.DataRoot, fs.SharedLockScreenDir, fs.ProjectZeroInstallDir, fs.ProjectZeroIconsDir));
            snapshots.Save(recorder.Snapshot);

            // User later modifies that file -> SHA-256 no longer matches
            fs.WriteAllText(externalFile, "user edited this!");

            var restoreRes = manager.RestoreSnapshot("snap-custom-file");
            Assert.True(restoreRes.Succeeded);
            Assert.True(fs.FileExists(externalFile));
            Assert.Equal("user edited this!", fs.ReadAllText(externalFile));
            Assert.Contains(restoreRes.Warnings, w => w.Contains("Preserved modified file", StringComparison.OrdinalIgnoreCase));
        }
    }
}
