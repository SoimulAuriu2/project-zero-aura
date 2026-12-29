using System.IO.Compression;
using System.Windows;
using ZeroAura.Core.Models;
using ZeroAura.Tests.Fakes;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;
using ZeroAura.UI.Shared.Controls;

namespace ZeroAura.Tests;

public sealed class PresetAndPortabilityTests
{
    private static string GetRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "ZeroAura.sln"))) return dir;
            dir = Path.GetDirectoryName(dir) ?? string.Empty;
        }
        throw new DirectoryNotFoundException("Could not locate ZeroAura.sln.");
    }

    [Fact]
    public void PresetService_RoundTripsSaveExportImportExtractAndDelete()
    {
        using var fs = new IsolatedTestFileSystem();
        string assetsRoot = ThemeManifestValidationTests.GetAssetsRoot();
        var paths = new AuraPaths(fs.DataRoot, fs.SharedLockScreenDir, fs.ProjectZeroInstallDir, fs.ProjectZeroIconsDir);
        var svc = new PresetService(paths, assetsRoot);

        string wallSrc = Path.Combine(assetsRoot, "wallpapers", "thumbnails", "aura-dark-obsidian-veil.png");
        var manifest = new AuraPresetManifest
        {
            Name = "My Studio Look",
            Author = "Tester",
            Description = "Custom slate preset with cyan tint and dark cursors.",
            ThemeId = "aura-dark",
            AppearanceMode = "Dark",
            AccentHex = "#63A9BA",
            IconTintHex = "#4EA8BE",
            CursorScheme = "W11ConceptDark",
            FontFamily = "Bahnschrift",
            Widgets = new AuraWidgetConfig
            {
                Enabled = true,
                ShowAnalogClock = true,
                ShowClock = true,
                ShowSystemStats = true,
                ShowCalendar = true,
                ShowBattery = true,
                ShowFocusTimer = true,
                ShowNotes = true,
                AnalogClockX = 64,
                CalendarY = 240,
                Opacity = 0.84
            }
        };

        var saved = svc.SavePersonalPreset(manifest, wallSrc, wallSrc);
        Assert.True(File.Exists(saved.ArchivePath));
        Assert.NotNull(saved.PreviewBytes);
        Assert.Single(svc.LoadPersonalPresets());

        string exportPath = Path.Combine(fs.DataRoot, "shared.aurapreset");
        svc.ExportPreset(saved.ArchivePath, exportPath);
        Assert.True(File.Exists(exportPath));

        svc.DeletePersonalPreset(saved.ArchivePath);
        Assert.Empty(svc.LoadPersonalPresets());

        var imported = svc.ImportPreset(exportPath);
        Assert.Equal("My Studio Look", imported.Manifest.Name);
        Assert.Equal("#4EA8BE", imported.Manifest.IconTintHex);
        Assert.Equal("Personal", imported.Manifest.Source);
        Assert.True(imported.Manifest.Widgets.ShowAnalogClock);
        Assert.True(imported.Manifest.Widgets.ShowCalendar);
        Assert.True(imported.Manifest.Widgets.ShowBattery);
        Assert.True(imported.Manifest.Widgets.ShowFocusTimer);
        Assert.True(imported.Manifest.Widgets.ShowNotes);
        Assert.Equal(64, imported.Manifest.Widgets.AnalogClockX);
        Assert.Equal(240, imported.Manifest.Widgets.CalendarY);
        Assert.Equal(0.84, imported.Manifest.Widgets.Opacity, precision: 2);

        string? extractedWall = svc.ExtractWallpaperFromPreset(imported.ArchivePath, Path.Combine(fs.DataRoot, "Walls"));
        Assert.NotNull(extractedWall);
        Assert.True(File.Exists(extractedWall!));
    }

    [Theory]
    [InlineData("../escape.png")]
    [InlineData("payload.ps1")]
    [InlineData("assets/runner.exe")]
    public void PresetService_RejectsUnsafeArchiveEntries(string badEntryName)
    {
        using var fs = new IsolatedTestFileSystem();
        string badZip = Path.Combine(fs.DataRoot, "bad.aurapreset");
        Directory.CreateDirectory(fs.DataRoot);

        using (var stream = new FileStream(badZip, FileMode.Create))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            var e = zip.CreateEntry("preset.json");
            using (var sw = new StreamWriter(e.Open())) sw.Write("{\"name\":\"Bad\"}");
            var bad = zip.CreateEntry(badEntryName);
            using (var sw = new StreamWriter(bad.Open())) sw.Write("evil");
        }

        Assert.Throws<InvalidDataException>(() => PresetService.ValidateArchiveAndReadManifest(badZip));
    }

    [Fact]
    public void BundledCommunityPresets_ValidateCleanly()
    {
        using var fs = new IsolatedTestFileSystem();
        string assetsRoot = ThemeManifestValidationTests.GetAssetsRoot();
        var paths = new AuraPaths(fs.DataRoot, fs.SharedLockScreenDir, fs.ProjectZeroInstallDir, fs.ProjectZeroIconsDir);
        var svc = new PresetService(paths, assetsRoot);

        var catalog = new ThemeCatalogService(fs, assetsRoot, paths);
        var wallIds = catalog.LoadWallpaperCatalog()!.Wallpapers.Select(w => w.Id).ToList();
        var themeIds = catalog.LoadAllThemes().Themes.Select(t => t.Manifest.Id).ToList();
        var community = svc.LoadCommunityPresets();
        Assert.Equal(8, community.Count);
        Assert.Equal(8, community.Select(p => p.Manifest.WallpaperId).Distinct().Count());
        foreach (var p in community)
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Manifest.Name));
            Assert.NotNull(p.PreviewBytes);
            Assert.Equal("Community", p.Manifest.Source);

            // Everything the preset switches to must exist in this build.
            Assert.Contains(p.Manifest.WallpaperId, wallIds);
            Assert.Contains(p.Manifest.ThemeId, themeIds);
            Assert.Equal(p.Manifest.Taskbar.Style == "FloatingDock", p.Manifest.Taskbar.FloatingDockEnabled);
            Assert.Empty(p.Manifest.Taskbar.PinnedApps); // Applying one must not replace the user's pins.
            Assert.True(p.Manifest.Widgets.LayoutWidth > 0);

            // Widgets never overlap and stay on screen, on the design screen and on smaller and larger ones.
            foreach (var (w, h) in new[] { (1536.0, 864.0), (1280.0, 720.0), (1366.0, 768.0), (2560.0, 1440.0), (3440.0, 1440.0) })
            {
                var cfg = p.Manifest.Widgets.Clone();
                AuraDesktopWidgetWindow.FitLayoutToScreen(cfg, w, h);
                var faces = AuraDesktopWidgetWindow.ShownFaces(cfg).Select(f => f.Face).ToList();
                Assert.NotEmpty(faces);
                for (int i = 0; i < faces.Count; i++)
                {
                    Assert.True(new Rect(0, 0, w, h - 80).Contains(faces[i]), $"{p.Manifest.Id} at {w}x{h}: {faces[i]}");
                    for (int j = i + 1; j < faces.Count; j++) Assert.False(faces[i].IntersectsWith(faces[j]), $"{p.Manifest.Id}: overlap");
                }
            }
            Assert.NotNull(svc.ExtractWallpaperFromPreset(p.ArchivePath, Path.Combine(fs.DataRoot, "Walls")));
            Assert.Equal(p.Manifest.Name, svc.CloneCommunityToPersonal(p.ArchivePath).Manifest.Name);
        }
    }

    [Fact]
    public void ApplyingBundledWallpaper_RemembersItsCatalogPath()
    {
        using var fs = new IsolatedTestFileSystem();
        var reg = new FakeRegistryStore();
        var paths = new AuraPaths(fs.DataRoot, fs.SharedLockScreenDir, fs.ProjectZeroInstallDir, fs.ProjectZeroIconsDir);
        var catalog = new ThemeCatalogService(fs, ThemeManifestValidationTests.GetAssetsRoot(), paths);
        var manager = new ThemeTransactionManager(reg, fs, new FakeShellNotifier(), paths, catalog, new SnapshotRepository(fs, paths), new AuraDiagnosticsLogger(fs, paths));
        var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;
        string wall = Path.Combine(catalog.AssetsRoot, "wallpapers", "4k", "aura-dark-azure-folds.png");

        Assert.True(manager.ApplyTheme(theme, new ThemeApplyOptions { ApplyWallpaper = true, WallpaperPathOverride = wall }).Succeeded);
        Assert.Equal(wall, manager.LoadUserState().ActiveWallpaperPath);

        string own = Path.Combine(fs.DataRoot, "own.png");
        File.Copy(wall, own);
        Assert.True(manager.ApplyTheme(theme, new ThemeApplyOptions { ApplyWallpaper = true, WallpaperPathOverride = own }).Succeeded);
        Assert.StartsWith(paths.InstalledWallpapersDir, manager.LoadUserState().ActiveWallpaperPath);
    }

    [Fact]
    public void TaskbarPreferenceApplier_WritesClassicMinimalAndFloatingSettings()
    {
        var reg = new FakeRegistryStore();
        using var fs = new IsolatedTestFileSystem();
        var paths = new AuraPaths(fs.DataRoot, fs.SharedLockScreenDir, fs.ProjectZeroInstallDir, fs.ProjectZeroIconsDir);
        var catalog = new ThemeCatalogService(fs, ThemeManifestValidationTests.GetAssetsRoot(), paths);
        var manifest = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;

        var recClassic = new TransactionRecorder(reg, fs, "tb1", "aura-dark", "classic");
        TaskbarPreferenceApplier.Apply(recClassic, manifest, new ThemeApplyOptions { TaskbarStyleOverride = AuraTaskbarStyle.Classic });
        Assert.Equal(0, reg.Read("HKCU", TaskbarPreferenceApplier.ExplorerAdvancedKey, "TaskbarAl").Value);
        Assert.Equal(2, reg.Read("HKCU", TaskbarPreferenceApplier.SearchKey, "SearchboxTaskbarMode").Value);

        var recFloat = new TransactionRecorder(reg, fs, "tb2", "aura-dark", "floating");
        TaskbarPreferenceApplier.Apply(recFloat, manifest, new ThemeApplyOptions { TaskbarStyleOverride = AuraTaskbarStyle.FloatingDock });
        Assert.Equal(1, reg.Read("HKCU", TaskbarPreferenceApplier.ExplorerAdvancedKey, "TaskbarAl").Value);
        Assert.Equal(0, reg.Read("HKCU", TaskbarPreferenceApplier.SearchKey, "SearchboxTaskbarMode").Value);
        Assert.Equal(0, reg.Read("HKCU", TaskbarPreferenceApplier.ExplorerAdvancedKey, "ShowTaskViewButton").Value);
        Assert.Equal(0, reg.Read("HKCU", TaskbarPreferenceApplier.ExplorerAdvancedKey, "TaskbarDa").Value);
    }

    [Fact]
    public void SourceFiles_ContainZeroHardcodedUserOrDrivePaths()
    {
        string srcRoot = Path.Combine(GetRepoRoot(), "src");
        var files = Directory.GetFiles(srcRoot, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                        && !f.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase)
                        && !f.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(files);
        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain(@"D:\Project Zero", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"C:\Users\", text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
