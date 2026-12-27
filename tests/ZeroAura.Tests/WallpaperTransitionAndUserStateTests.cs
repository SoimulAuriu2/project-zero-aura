using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;
using ZeroAura.Tests.Fakes;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.Tests;

public sealed class WallpaperTransitionAndUserStateTests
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

    [Theory]
    [InlineData(AuraWallpaperTransition.Grow)]
    [InlineData(AuraWallpaperTransition.Wipe)]
    [InlineData(AuraWallpaperTransition.Wave)]
    [InlineData(AuraWallpaperTransition.Center)]
    [InlineData(AuraWallpaperTransition.Outer)]
    [InlineData(AuraWallpaperTransition.Fade)]
    public void AuraUserState_RoundTripsAllWallpaperTransitionModes(AuraWallpaperTransition mode)
    {
        var state = new AuraUserState
        {
            ActiveThemeId = "aura-dark",
            WallpaperTransition = mode.ToString()
        };

        string json = AuraJson.Serialize(state);
        var parsed = AuraJson.Deserialize<AuraUserState>(json);

        Assert.Equal(mode.ToString(), parsed.WallpaperTransition);
        Assert.Equal(mode, Enum.Parse<AuraWallpaperTransition>(parsed.WallpaperTransition));
    }

    [Fact]
    public void IndividualModuleApplies_EachCreateSnapshotAndRestoreCleanly()
    {
        var (manager, reg, fs, shell, paths, catalog) = CreateHarness();
        using (fs)
        {
            var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;

            // Seed baseline
            reg.Write("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme", 1, "DWord");
            reg.Write("HKCU", WallpaperApplier.DesktopKey, "WallPaper", @"C:\Stock\base.png", "String");
            reg.Write("HKCU", SoundSchemeApplier.SchemesRootKey, "", ".Default", "String");
            reg.Write("HKCU", TaskbarPreferenceApplier.ExplorerAdvancedKey, "TaskbarAl", 0, "DWord");

            // 1. Appearance only
            var r1 = manager.ApplyTheme(theme, new ThemeApplyOptions
            {
                ApplyAppearance = true,
                AppearanceModeOverride = AuraAppearanceMode.Dark,
                AccentHexOverride = "#72B6C4",
                ApplyWallpaper = false,
                ApplyIcons = false,
                ApplySounds = false,
                ApplyTaskbarPreferences = false
            });
            Assert.True(r1.Succeeded);
            Assert.Equal(0, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value);
            Assert.Equal(@"C:\Stock\base.png", reg.Read("HKCU", WallpaperApplier.DesktopKey, "WallPaper").Value);
            Assert.True(manager.RestoreSnapshot(r1.SnapshotId).Succeeded);
            Assert.Equal(1, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value);

            // 2. Wallpaper only
            var r2 = manager.ApplyTheme(theme, new ThemeApplyOptions
            {
                ApplyAppearance = false,
                ApplyWallpaper = true,
                ApplyIcons = false,
                ApplySounds = false,
                ApplyTaskbarPreferences = false
            });
            Assert.True(r2.Succeeded);
            Assert.NotNull(shell.LastWallpaperPath);
            Assert.Equal(1, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value);
            Assert.True(manager.RestoreSnapshot(r2.SnapshotId).Succeeded);
            Assert.Equal(@"C:\Stock\base.png", reg.Read("HKCU", WallpaperApplier.DesktopKey, "WallPaper").Value);

            // 3. Icons only
            var r3 = manager.ApplyTheme(theme, new ThemeApplyOptions
            {
                ApplyAppearance = false,
                ApplyWallpaper = false,
                ApplyIcons = true,
                IconModeOverride = AuraIconMode.ZeroAura,
                ApplySounds = false,
                ApplyTaskbarPreferences = false
            });
            Assert.True(r3.Succeeded);
            Assert.Equal("ZeroAura", reg.Read("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.ActiveIconOwnerValue).Value);
            Assert.True(manager.RestoreSnapshot(r3.SnapshotId).Succeeded);
            Assert.False(reg.Read("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.ActiveIconOwnerValue).Exists);

            // 4. Sounds only
            var r4 = manager.ApplyTheme(theme, new ThemeApplyOptions
            {
                ApplyAppearance = false,
                ApplyWallpaper = false,
                ApplyIcons = false,
                ApplySounds = true,
                ApplyTaskbarPreferences = false
            });
            Assert.True(r4.Succeeded);
            Assert.Equal("ZeroAura", reg.Read("HKCU", SoundSchemeApplier.SchemesRootKey, "").Value);
            Assert.True(manager.RestoreSnapshot(r4.SnapshotId).Succeeded);
            Assert.Equal(".Default", reg.Read("HKCU", SoundSchemeApplier.SchemesRootKey, "").Value);

            // 5. Taskbar only
            var r5 = manager.ApplyTheme(theme, new ThemeApplyOptions
            {
                ApplyAppearance = false,
                ApplyWallpaper = false,
                ApplyIcons = false,
                ApplySounds = false,
                ApplyTaskbarPreferences = true,
                TaskbarStyleOverride = AuraTaskbarStyle.MinimalTranslucent
            });
            Assert.True(r5.Succeeded);
            Assert.Equal(1, reg.Read("HKCU", TaskbarPreferenceApplier.ExplorerAdvancedKey, "TaskbarAl").Value);
            Assert.True(manager.RestoreSnapshot(r5.SnapshotId).Succeeded);
            Assert.Equal(0, reg.Read("HKCU", TaskbarPreferenceApplier.ExplorerAdvancedKey, "TaskbarAl").Value);
        }
    }
}
