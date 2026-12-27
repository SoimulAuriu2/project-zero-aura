using ZeroAura.Core.Models;
using ZeroAura.Tests.Fakes;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.Tests;

public sealed class FirstRunWizardTests
{
    private static string GetRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "ZeroAura.sln")))
            {
                return dir;
            }
            dir = Path.GetDirectoryName(dir) ?? string.Empty;
        }
        throw new DirectoryNotFoundException("Could not locate ZeroAura.sln from test output directory.");
    }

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
    [InlineData(AuraIconMode.ZeroAura)]
    [InlineData(AuraIconMode.Mixed)]
    [InlineData(AuraIconMode.ProjectZeroSync)]
    [InlineData(AuraIconMode.WindowsDefault)]
    public void WizardApplyAndRestore_RoundTripsAllIconModesAndSoundToggle(AuraIconMode iconMode)
    {
        var (manager, reg, fs, shell, paths, catalog) = CreateHarness();
        using (fs)
        {
            // Seed pre-existing user appearance
            reg.Write("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme", 1, "DWord");
            reg.Write("HKCU", AppearanceApplier.PersonalizeKey, "SystemUsesLightTheme", 1, "DWord");
            reg.Write("HKCU", SoundSchemeApplier.SchemesRootKey, "", ".Default", "String");

            var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;
            var opts = new ThemeApplyOptions
            {
                ApplyIcons = true,
                IconModeOverride = iconMode,
                ApplySounds = true,
                DisableAllSounds = iconMode == AuraIconMode.WindowsDefault,
                ApplyLockScreen = false,
                ApplyWallpaper = true,
                ApplyTaskbarPreferences = true,
                TaskbarStyleOverride = AuraTaskbarStyle.MinimalTranslucent
            };

            var apply = manager.ApplyTheme(theme, opts);
            Assert.True(apply.Succeeded, string.Join(" | ", apply.Errors));
            Assert.True(apply.Verified);
            Assert.Equal(0, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value);
            Assert.Equal(opts.DisableAllSounds ? ".None" : "ZeroAura", reg.Read("HKCU", SoundSchemeApplier.SchemesRootKey, "").Value);
            Assert.NotNull(shell.LastWallpaperPath);

            var restore = manager.RestoreSnapshot(apply.SnapshotId!);
            Assert.True(restore.Succeeded, string.Join(" | ", restore.Errors));
            Assert.Equal(1, reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value);
            Assert.Equal(".Default", reg.Read("HKCU", SoundSchemeApplier.SchemesRootKey, "").Value);
        }
    }

    [Fact]
    public void WizardPreviewDryRun_LeavesRegistryAndFilesUntouched()
    {
        var (manager, reg, fs, shell, paths, catalog) = CreateHarness();
        using (fs)
        {
            var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-lavender").Manifest;
            var opts = new ThemeApplyOptions
            {
                DryRun = true,
                ApplyLockScreen = true,
                ApplySounds = true,
                DisableAllSounds = false,
                ApplyIcons = true,
                IconModeOverride = AuraIconMode.ZeroAura,
                ApplyTaskbarPreferences = true,
                TaskbarStyleOverride = AuraTaskbarStyle.FloatingDock
            };

            var result = manager.ApplyTheme(theme, opts);
            Assert.False(result.Succeeded);
            Assert.True(result.IsDryRun);
            Assert.NotEmpty(result.PlannedActions);
            Assert.Equal(0, reg.WriteCount);
            Assert.Null(shell.LastWallpaperPath);
            Assert.False(fs.DirectoryExists(paths.InstalledRootDir));
        }
    }

    [Theory]
    [InlineData("src/ZeroAura.Personalization/MainWindow.xaml")]
    [InlineData("src/ZeroAura.FirstRun/MainWindow.xaml")]
    [InlineData("src/ZeroAura.Personalization/ViewModels/PersonalizationViewModel.cs")]
    [InlineData("src/ZeroAura.FirstRun/ViewModels/FirstRunViewModel.cs")]
    public void UserFacingUiFiles_ContainNoEmOrEnDashes(string relativePath)
    {
        string fullPath = Path.Combine(GetRepoRoot(), relativePath);
        string text = File.ReadAllText(fullPath);

        Assert.DoesNotContain("\u2014", text);
        Assert.DoesNotContain("\u2013", text);
    }

    [Theory]
    [InlineData("src/ZeroAura.Personalization/MainWindow.xaml")]
    [InlineData("src/ZeroAura.FirstRun/MainWindow.xaml")]
    public void CustomWindowChrome_DisablesGlassMarginsAndAeroCaptionButtons(string relativePath)
    {
        string fullPath = Path.Combine(GetRepoRoot(), relativePath);
        string xaml = File.ReadAllText(fullPath);

        Assert.Contains("GlassFrameThickness=\"0\"", xaml);
        Assert.Contains("UseAeroCaptionButtons=\"False\"", xaml);
    }
}
