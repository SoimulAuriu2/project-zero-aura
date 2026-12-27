using ZeroAura.Core.Design;
using ZeroAura.Core.Models;
using ZeroAura.Tests.Fakes;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.Tests;

public sealed class ThemeEngineApplyAndVerifyTests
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
    [InlineData("aura-light", 1)]
    [InlineData("aura-dark", 0)]
    [InlineData("aura-lavender", 1)]
    public void ApplyBuiltInTheme_SucceedsVerifiesAndStagesAllAssets(string themeId, int expectedLightDword)
    {
        var (manager, reg, fs, shell, paths, catalog) = CreateHarness();
        using (fs)
        {
            var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == themeId).Manifest;
            var progressEvents = new List<ThemeApplyProgress>();

            var result = manager.ApplyTheme(theme, new ThemeApplyOptions(), new SyncProgress<ThemeApplyProgress>(p => progressEvents.Add(p)));

            Assert.True(result.Succeeded, string.Join(" | ", result.Errors));
            Assert.False(result.RolledBack);
            Assert.True(result.Verified);
            Assert.NotNull(result.SnapshotPath);
            Assert.True(fs.FileExists(result.SnapshotPath!));
            Assert.Contains(progressEvents, p => p.Percent == 100);

            Assert.Equal(expectedLightDword, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value);
            Assert.Equal(expectedLightDword, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "SystemUsesLightTheme").Value);
            Assert.Equal(1, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "EnableTransparency").Value);
            Assert.True(reg.Read("HKCU", AppearanceApplier.ExplorerAccentKey, "AccentPalette").Value is byte[] bytes && bytes.Length == 32);

            Assert.NotNull(shell.LastWallpaperPath);
            Assert.True(fs.FileExists(shell.LastWallpaperPath!));
            Assert.Equal(34, fs.EnumerateFiles(Path.Combine(paths.InstalledIconsDir, "aura-default"), "*.ico").Count);
            Assert.Equal(6, fs.EnumerateFiles(paths.InstalledSoundsDir, "*.wav").Count);
            Assert.Equal("ZeroAura", reg.Read("HKCU", SoundSchemeApplier.SchemesRootKey, "").Value);
            Assert.Equal("ZeroAura", reg.Read("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.ActiveIconOwnerValue).Value);
            Assert.Contains("ImmersiveColorSet", shell.Broadcasts);
            Assert.Equal(1, shell.IconNotifyCount);
        }
    }

    [Fact]
    public void DryRun_PlansActionsWithoutTouchingRegistryOrFiles()
    {
        var (manager, reg, fs, shell, paths, catalog) = CreateHarness();
        using (fs)
        {
            var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;
            var result = manager.ApplyTheme(theme, new ThemeApplyOptions { DryRun = true, ApplyLockScreen = true });

            Assert.False(result.Succeeded);
            Assert.True(result.IsDryRun);
            Assert.True(result.PlannedActions.Count >= 5);
            Assert.Equal(0, reg.WriteCount);
            Assert.Null(shell.LastWallpaperPath);
            Assert.False(fs.DirectoryExists(paths.InstalledRootDir));
        }
    }

    [Fact]
    public void InvalidManifest_FailsPreFlightWithZeroWrites()
    {
        var (manager, reg, fs, _, _, _) = CreateHarness();
        using (fs)
        {
            var bad = AuraPalettes.CreateAuraDarkManifest();
            bad.Assets.DesktopWallpaper4K = "../hack.ps1";

            var result = manager.ApplyTheme(bad);
            Assert.False(result.Succeeded);
            Assert.NotEmpty(result.Errors);
            Assert.Equal(0, reg.WriteCount);
        }
    }

    [Fact]
    public void LockScreen_UnelevatedWarnsCleanly_ElevatedProWrites_ElevatedHomeWarns()
    {
        var (manager, reg, fs, shell, _, catalog) = CreateHarness();
        using (fs)
        {
            var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;

            // Unelevated
            var res1 = manager.ApplyTheme(theme, new ThemeApplyOptions { ApplyLockScreen = true });
            Assert.True(res1.Succeeded);
            Assert.Contains(res1.Warnings, w => w.Contains("Administrator", StringComparison.OrdinalIgnoreCase));
            Assert.False(reg.Read("HKLM", WallpaperApplier.PersonalizationCspKey, "LockScreenImagePath").Exists);

            // Elevated Pro
            shell.IsElevated = true;
            shell.WindowsEdition = "Professional";
            reg.AllowHklmWrites = true;
            var res2 = manager.ApplyTheme(theme, new ThemeApplyOptions { ApplyLockScreen = true });
            Assert.True(res2.Succeeded);
            Assert.True(reg.Read("HKLM", WallpaperApplier.PersonalizationCspKey, "LockScreenImagePath").Exists);
            Assert.Equal(1, reg.Read("HKLM", WallpaperApplier.PersonalizationCspKey, "LockScreenImageStatus").Value);

            // Elevated Home (Core)
            shell.WindowsEdition = "Core";
            var res3 = manager.ApplyTheme(theme, new ThemeApplyOptions { ApplyLockScreen = true });
            Assert.True(res3.Succeeded);
            Assert.Contains(res3.Warnings, w => w.Contains("Home", StringComparison.OrdinalIgnoreCase));
        }
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
