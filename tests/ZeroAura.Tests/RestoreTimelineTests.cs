using ZeroAura.Core.Models;
using ZeroAura.Tests.Fakes;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.Tests;

public sealed class RestoreTimelineTests
{
    private static ThemeApplyOptions Only(Action<ThemeApplyOptions> set)
    {
        var o = new ThemeApplyOptions { ApplyAppearance = false, ApplyWallpaper = false, ApplyIcons = false, ApplySounds = false, ApplyTaskbarPreferences = false };
        set(o);
        return o;
    }

    [Fact]
    public void RestoringAnOlderSnapshot_UndoesEverythingSince_AndCanBeUndone()
    {
        using var fs = new IsolatedTestFileSystem();
        var reg = new FakeRegistryStore();
        var shell = new FakeShellNotifier();
        var paths = new AuraPaths(fs.DataRoot, fs.SharedLockScreenDir, fs.ProjectZeroInstallDir, fs.ProjectZeroIconsDir);
        var catalog = new ThemeCatalogService(fs, ThemeManifestValidationTests.GetAssetsRoot(), paths);
        var snaps = new SnapshotRepository(fs, paths);
        var manager = new ThemeTransactionManager(reg, fs, shell, paths, catalog, snaps, new AuraDiagnosticsLogger(fs, paths));
        var theme = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;
        string Wall(string f) => Path.Combine(catalog.AssetsRoot, "wallpapers", "laptop", f);
        object? RegWall() => reg.Read("HKCU", WallpaperApplier.DesktopKey, "WallPaper").Value;
        object? Light() => reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value;

        reg.Write("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme", 1, "DWord");
        var start = manager.LoadUserState();
        start.ActiveAppearanceMode = "Light";
        start.ActiveIconMode = "WindowsDefault";
        start.Widgets.ClockX = 111;
        manager.SaveUserState(start);

        Assert.True(manager.ApplyTheme(theme, Only(o => { o.ApplyWallpaper = true; o.WallpaperPathOverride = Wall("aura-dark-azure-folds.png"); })).Succeeded);
        object? firstWall = RegWall();
        var icons = manager.ApplyTheme(theme, Only(o => { o.ApplyIcons = true; o.IconModeOverride = AuraIconMode.ZeroAura; }));
        Assert.True(icons.Succeeded);
        Assert.False(shell.LastRestartExplorer);

        // A preset: also moves widgets, which the app saves before applying.
        var before = manager.LoadUserState();
        var changed = manager.LoadUserState();
        changed.Widgets.ClockX = 999;
        manager.SaveUserState(changed);
        Assert.True(manager.ApplyTheme(theme, Only(o =>
        {
            o.ApplyAppearance = o.ApplyWallpaper = o.ChangesLayout = true;
            o.AppearanceModeOverride = AuraAppearanceMode.Dark;
            o.WallpaperPathOverride = Wall("aura-dark-graphite-folds.png");
            o.PreviousState = before;
            o.Description = "Applied preset Test";
        })).Succeeded);
        object? presetWall = RegWall();
        Assert.NotEqual(firstWall, presetWall);

        // Back to before the icons: the later preset has to go as well.
        var res = manager.RestoreSnapshot(icons.SnapshotId);
        Assert.True(res.Succeeded, string.Join("; ", res.Errors));
        var st = manager.LoadUserState();
        Assert.Equal(firstWall, RegWall());
        Assert.Equal(firstWall, shell.LastWallpaperPath);
        Assert.Equal(1, Light());
        Assert.Equal(("Light", "WindowsDefault", 111.0), (st.ActiveAppearanceMode, st.ActiveIconMode, st.Widgets.ClockX));
        Assert.False(reg.Read("HKCU", @"Software\Classes\Directory\DefaultIcon", "").Exists);

        // The restore is on the list and can be undone, which needs the preset's wallpaper file.
        Assert.StartsWith("Went back to before: Changed icons", snaps.ListSnapshots()[0].Description);
        Assert.True(manager.RestoreLatestSnapshot().Succeeded);
        Assert.Equal("Undid a restore", snaps.ListSnapshots()[0].Description);
        st = manager.LoadUserState();
        Assert.Equal(presetWall, RegWall());
        Assert.True(fs.FileExists((string)presetWall!));
        Assert.Equal(0, Light());
        Assert.Equal(("Dark", "ZeroAura", 999.0), (st.ActiveAppearanceMode, st.ActiveIconMode, st.Widgets.ClockX));
        Assert.True(reg.Read("HKCU", @"Software\Classes\Directory\DefaultIcon", "").Exists);
    }

    [Fact]
    public void OldSnapshots_GetANameFromTheirContents()
    {
        var s = new RestorationSnapshot { Description = "Before applying Aura Dark" };
        s.RegistryBackups.Add(new RegistryValueBackup { KeyPath = WallpaperApplier.DesktopKey, ValueName = "WallPaper" });
        Assert.Equal("Changed wallpaper", SnapshotNames.For(s));
        foreach (string key in new[] { AppearanceApplier.PersonalizeKey, @"Software\Classes\Folder\DefaultIcon", CursorApplier.CursorsKey })
            s.RegistryBackups.Add(new RegistryValueBackup { KeyPath = key });
        Assert.Equal("Applied Aura Dark", SnapshotNames.For(s));
        s.Description = "Applied preset Beach";
        Assert.Equal("Applied preset Beach", SnapshotNames.For(s));
    }
}
