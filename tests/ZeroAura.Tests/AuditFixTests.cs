using ZeroAura.Core.Models;
using ZeroAura.Tests.Fakes;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Tests;

public sealed class AuditFixTests : IDisposable
{
    private readonly FakeRegistryStore _reg = new();
    private readonly IsolatedTestFileSystem _fs = new();
    private readonly AuraPaths _paths;
    private readonly ThemeCatalogService _catalog;

    public AuditFixTests()
    {
        _paths = new AuraPaths(_fs.DataRoot, _fs.SharedLockScreenDir, _fs.ProjectZeroInstallDir, _fs.ProjectZeroIconsDir);
        _catalog = new ThemeCatalogService(_fs, ThemeManifestValidationTests.GetAssetsRoot(), _paths);
    }

    public void Dispose() => _fs.Dispose();

    private ThemeTransactionManager NewManager(FakeShellNotifier? shell = null) =>
        new(_reg, _fs, shell ?? new FakeShellNotifier(), _paths, _catalog, new SnapshotRepository(_fs, _paths), new AuraDiagnosticsLogger(_fs, _paths));

    private AuraThemeManifest Theme => _catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;

    private static AuraUserState StateWithPin(string name) =>
        new() { PinnedDockApps = [new AuraDockAppItem { Name = name, TargetPath = "x.exe" }] };

    [Fact]
    public void DeniedTaskbarDa_IsAWarning_ForApplyRestoreAndReset()
    {
        _reg.DenyWrite = value => value == "TaskbarDa";
        var manager = NewManager();

        var apply = manager.ApplyTheme(Theme, new ThemeApplyOptions { ApplyTaskbarPreferences = true });
        Assert.True(apply.Succeeded, string.Join(" | ", apply.Errors));
        Assert.Contains(apply.Warnings, w => w.Contains("Widgets button"));
        Assert.True(_reg.Read("HKCU", TaskbarPreferenceApplier.SearchKey, "SearchboxTaskbarMode").Exists);

        // The denied value is not in the snapshot, so restoring does not fail on it.
        var restore = manager.RestoreSnapshot(apply.SnapshotId);
        Assert.True(restore.Succeeded, string.Join(" | ", restore.Errors));

        var reset = manager.ResetToWindowsDefaults();
        Assert.True(reset.Succeeded, string.Join(" | ", reset.Errors));
        Assert.Equal("windows-default", manager.LoadUserState().ActiveThemeId);
    }

    [Fact]
    public void DamagedState_LoadsBackup_AndNextSaveKeepsPins()
    {
        var manager = NewManager();
        manager.SaveUserState(StateWithPin("first"));
        manager.SaveUserState(StateWithPin("second"));
        File.WriteAllText(_paths.StateFilePath, "{ \"pinned");

        var reloaded = NewManager();
        var state = reloaded.LoadUserState();
        Assert.Equal("first", state.PinnedDockApps.Single().Name);
        reloaded.SaveUserState(state);

        Assert.Equal("first", NewManager().LoadUserState().PinnedDockApps.Single().Name);
        Assert.True(File.Exists(_paths.StateFilePath + ".corrupt"));
        Assert.False(File.Exists(_paths.StateFilePath + ".tmp"));
    }

    [Fact]
    public void LockedState_NeverGetsOverwrittenWithDefaults()
    {
        NewManager().SaveUserState(StateWithPin("mine"));

        var manager = NewManager();
        using (new FileStream(_paths.StateFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var state = manager.LoadUserState();
            manager.SaveUserState(state);
        }
        manager.SaveUserState(new AuraUserState());

        Assert.Equal("mine", NewManager().LoadUserState().PinnedDockApps.Single().Name);
    }

    [Fact]
    public void LockedState_DuringSave_DoesNotThrow_AndKeepsOldContent()
    {
        var manager = NewManager();
        manager.SaveUserState(StateWithPin("mine"));
        using (new FileStream(_paths.StateFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            manager.SaveUserState(StateWithPin("new"));
        }
        Assert.Equal("mine", manager.LoadUserState().PinnedDockApps.Single().Name);
        manager.SaveUserState(StateWithPin("new"));
        Assert.Equal("new", manager.LoadUserState().PinnedDockApps.Single().Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reset_KeepsIconFiles_UntilSystemWideEntriesAreCleared(bool elevated)
    {
        var manager = NewManager();
        Assert.True(manager.ApplyTheme(Theme).Succeeded);
        string ico = _fs.EnumerateFiles(_paths.InstalledIconsDir, "folder.ico", recursive: true)[0];
        _reg.AllowHklmWrites = true;
        _reg.Write("HKLM", IconPackApplier.ShellIconsKey, "3", ico + ",0", "String");
        _reg.AllowHklmWrites = elevated;

        var reset = manager.ResetToWindowsDefaults();

        Assert.True(reset.Succeeded);
        Assert.Equal(!elevated, File.Exists(ico));
        Assert.Equal(!elevated, reset.Warnings.Any(w => w.Contains("administrator approval")));
        Assert.Empty(_fs.EnumerateFiles(_paths.InstalledWallpapersDir, "*", recursive: true));
    }

    [Theory]
    [InlineData("explorer.exe", "", true)]
    [InlineData("ms-settings:", "", true)]
    [InlineData(@"shell:AppsFolder\Contoso.App_123!App", "", true)]
    [InlineData(@"C:\Windows\notepad.exe", "", true)]
    [InlineData(@"C:\Windows\notepad.exe", "/x", false)]
    [InlineData(@"\\server\share\a.exe", "", false)]
    [InlineData("//server/share/a.exe", "", false)]
    [InlineData(@"\/server\share\a.exe", "", false)]
    [InlineData("\" \\\\server\\share\\a.exe\"", "", false)]
    [InlineData(@"\\?\UNC\server\share\a.exe", "", false)]
    [InlineData("%PZ_TEST_UNC%\\a.exe", "", false)]
    [InlineData("file://server/share/a.exe", "", false)]
    [InlineData("https://example.com/a.exe", "", false)]
    [InlineData("search-ms:query=a", "", false)]
    [InlineData("", "", false)]
    public void SharedPins_AllowOnlyLocalAppsWithoutArguments(string target, string args, bool expected)
    {
        Environment.SetEnvironmentVariable("PZ_TEST_UNC", @"\\server\share");
        Assert.Equal(expected, PresetService.IsSafeSharedPin(new AuraDockAppItem { Name = "a", TargetPath = target, Arguments = args }));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void ImportPreset_KeepsOnlyApprovedSafePins(bool? answer, int expectedPins)
    {
        var svc = new PresetService(_paths, ThemeManifestValidationTests.GetAssetsRoot());
        var saved = svc.SavePersonalPreset(new AuraPresetManifest
        {
            Name = "Shared",
            Taskbar = new AuraTaskbarConfig
            {
                PinnedApps =
                [
                    new() { Name = "Good", TargetPath = "explorer.exe" },
                    new() { Name = "Args", TargetPath = "powershell.exe", Arguments = "-c calc" },
                    new() { Name = "Net", TargetPath = @"\\server\share\a.exe" }
                ]
            }
        });
        string shared = Path.Combine(_fs.TempRoot, "shared.aurapreset");
        svc.ExportPreset(saved.ArchivePath, shared);
        svc.DeletePersonalPreset(saved.ArchivePath); // it comes from someone else

        int blocked = -1;
        var entry = answer == null
            ? svc.ImportPreset(shared)
            : svc.ImportPreset(shared, (_, n) => { blocked = n; return answer.Value; });

        Assert.Equal(expectedPins, entry.Manifest.Taskbar.PinnedApps.Count);
        Assert.Equal(expectedPins, svc.LoadPersonalPresets().Single().Manifest.Taskbar.PinnedApps.Count);
        if (answer != null) Assert.Equal(2, blocked);
    }

    [Fact]
    public void ImportPreset_NeverReplacesOneYouAlreadyHave()
    {
        var svc = new PresetService(_paths, ThemeManifestValidationTests.GetAssetsRoot());
        var mine = svc.SavePersonalPreset(new AuraPresetManifest { Name = "Mine" });
        string shared = Path.Combine(_fs.TempRoot, "shared.aurapreset");
        svc.ExportPreset(mine.ArchivePath, shared);

        var theirs = svc.ImportPreset(shared);

        Assert.NotEqual(mine.ArchivePath, theirs.ArchivePath);
        Assert.Equal(2, svc.LoadPersonalPresets().Count);
    }

    [Fact]
    public void Apply_SavesTheUndoRecordBeforeItChangesWindows()
    {
        var snapshots = new SnapshotRepository(_fs, _paths);
        var unrecorded = new List<string>();
        int writes = 0;
        _reg.FailOnWrite = (_, _, value) =>
        {
            writes++;
            // What a crash at this moment would leave behind.
            if (!snapshots.ListSnapshots().Any(s => s.RegistryBackups.Any(b => b.ValueName == value))) unrecorded.Add(value);
            return false;
        };

        var apply = NewManager().ApplyTheme(Theme, new ThemeApplyOptions());

        Assert.True(apply.Succeeded);
        Assert.True(writes > 1);
        Assert.Empty(unrecorded);
        Assert.Empty(_fs.EnumerateFiles(_paths.SnapshotsDir, "*.journal"));
    }

    [Fact]
    public void Reset_ThatFailsHalfway_PutsBackWhatItChanged()
    {
        _reg.Write("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme", 0, "DWord");
        _reg.FailOnWrite = (_, _, value) => value == "EnableTransparency";

        Assert.False(NewManager().ResetToWindowsDefaults().Succeeded);

        Assert.Equal(0, _reg.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value);
    }

    private static ThemeApplyOptions Only(Action<ThemeApplyOptions> set)
    {
        var o = new ThemeApplyOptions { ApplyAppearance = false, ApplyWallpaper = false, ApplyIcons = false, ApplySounds = false, ApplyTaskbarPreferences = false };
        set(o);
        return o;
    }

    private string NewImage(string name, byte fill)
    {
        string path = Path.Combine(_fs.TempRoot, name);
        File.WriteAllBytes(path, Enumerable.Repeat(fill, 100_000).ToArray());
        return path;
    }

    private string? LiveWallpaper => _reg.Read("HKCU", WallpaperApplier.DesktopKey, "WallPaper").Value as string;

    [Fact]
    public void PartialApply_SavesOnlyTheAppliedSection()
    {
        var manager = NewManager();
        manager.SaveUserState(new AuraUserState
        {
            ActiveThemeId = "aura-lavender", ActiveAppearanceMode = "Light", ActiveAccentHex = "#123456", ActiveIconMode = "Mixed",
            ActiveSoundScheme = ".None", ActiveTaskbarStyle = "Classic", ActiveCursorScheme = "AuraDark"
        });

        Assert.True(manager.ApplyTheme(Theme, Only(o => { o.ApplyWallpaper = true; o.TaskbarConfigOverride = new AuraTaskbarConfig { HideSearch = false }; })).Succeeded);

        var s = manager.LoadUserState();
        Assert.Equal(("aura-lavender", "Light", "#123456", "Mixed"), (s.ActiveThemeId, s.ActiveAppearanceMode, s.ActiveAccentHex, s.ActiveIconMode));
        Assert.Equal((".None", "Classic", "AuraDark", true), (s.ActiveSoundScheme, s.ActiveTaskbarStyle, s.ActiveCursorScheme, s.TaskbarHideSearch));
        Assert.EndsWith("aura-dark-obsidian-veil.png", s.ActiveWallpaperPath); // The catalog file, not the installed copy.
    }

    [Fact]
    public void Wallpaper_ReapplyingInstalledFile_Works_AndRestoreBringsBackPreviousLargeImage()
    {
        var shell = new FakeShellNotifier();
        var manager = NewManager(shell);
        manager.ApplyTheme(Theme, Only(o => { o.ApplyWallpaper = true; o.WallpaperPathOverride = NewImage("a.png", 1); }));
        string first = LiveWallpaper!;

        // The saved wallpaper is the installed copy itself; hold it open so any copy onto it would fail.
        using (new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.True(manager.ApplyTheme(Theme, Only(o => { o.ApplyWallpaper = true; o.WallpaperPathOverride = first; })).Succeeded);
        }
        Assert.Equal(first, LiveWallpaper);

        var second = manager.ApplyTheme(Theme, Only(o => { o.ApplyWallpaper = true; o.WallpaperPathOverride = NewImage("b.png", 2); }));
        Assert.NotEqual(first, LiveWallpaper);

        Assert.True(manager.RestoreSnapshot(second.SnapshotId).Succeeded);
        Assert.Equal(first, LiveWallpaper);
        Assert.Equal(first, shell.LastWallpaperPath);
        Assert.Equal(1, File.ReadAllBytes(first)[0]);
    }

    [Fact]
    public void Restore_RefreshesOnlyWhatTheSnapshotChanged()
    {
        var shell = new FakeShellNotifier();
        var manager = NewManager(shell);
        var sounds = manager.ApplyTheme(Theme, Only(o => o.ApplySounds = true));
        manager.RestoreSnapshot(sounds.SnapshotId);
        Assert.Null(shell.LastWallpaperPath);
        Assert.Equal(0, shell.CursorRefreshCount);

        var cursors = manager.ApplyTheme(Theme, Only(o => { o.ApplyCursors = true; o.CursorSchemeOverride = "AuraDark"; }));
        int before = shell.CursorRefreshCount;
        manager.RestoreSnapshot(cursors.SnapshotId);
        Assert.Equal(before + 1, shell.CursorRefreshCount);
    }

    public static TheoryData<string, bool> IniCases => new()
    {
        { "[.ShellClassInfo]\r\nInfoTip=Mine\r\nIconResource=C:\\mine.ico,3\r\nIconFile=x\r\n\r\n[ViewState]\r\nMode=4\r\n", true },
        { "[.ShellClassInfo]\r\nInfoTip=Mine\r\nIconResource=C:\\mine.ico,3\r\nIconFile=x\r\n\r\n[ViewState]\r\nMode=4\r\n", false },
        { "[ViewState]\nMode=4", true },
        { "[.ShellClassInfo]\r\nInfoTip=No icon here", false }
    };

    [Theory]
    [MemberData(nameof(IniCases))]
    public void DesktopIni_KeepsOtherLines_AndOriginalComesBack(string original, bool viaReset)
    {
        var manager = NewManager();
        string ini = Path.Combine(_fs.GetSpecialFolderPath(Environment.SpecialFolder.MyDocuments), "desktop.ini");
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(original);
        _fs.WriteAllBytes(ini, bytes);

        // Twice: the second apply must not save our own line as the original.
        Assert.True(manager.ApplyTheme(Theme, Only(o => o.ApplyIcons = true)).Succeeded);
        Assert.True(manager.ApplyTheme(Theme, Only(o => o.ApplyIcons = true)).Succeeded);
        string themed = System.Text.Encoding.Unicode.GetString(_fs.ReadAllBytes(ini));
        Assert.Contains("folder-documents.ico", themed);
        Assert.DoesNotContain("C:\\mine.ico", themed);
        foreach (string line in original.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("IconResource"))) Assert.Contains(line, themed);

        if (viaReset) Assert.True(manager.ResetToWindowsDefaults().Succeeded);
        else Assert.True(manager.ApplyTheme(Theme, Only(o => { o.ApplyIcons = true; o.IconModeOverride = AuraIconMode.WindowsDefault; })).Succeeded);
        Assert.Equal(bytes, _fs.ReadAllBytes(ini));
    }

    [Fact]
    public void DesktopIni_EditedByUserWhileThemed_KeepsTheEdit_AndGetsTheOldIconBack()
    {
        var manager = NewManager();
        string ini = Path.Combine(_fs.GetSpecialFolderPath(Environment.SpecialFolder.MyDocuments), "desktop.ini");
        _fs.WriteAllBytes(ini, System.Text.Encoding.UTF8.GetBytes("[.ShellClassInfo]\r\nIconResource=C:\\mine.ico,3\r\n"));
        manager.ApplyTheme(Theme, Only(o => o.ApplyIcons = true));
        string themed = System.Text.Encoding.Unicode.GetString(_fs.ReadAllBytes(ini)).TrimStart('\uFEFF');
        _fs.SetFileAttributes(ini, FileAttributes.Normal);
        _fs.WriteAllBytes(ini, System.Text.Encoding.Unicode.GetBytes(themed + "InfoTip=Later\r\n"));

        Assert.True(manager.ResetToWindowsDefaults().Succeeded);

        string text = System.Text.Encoding.Unicode.GetString(_fs.ReadAllBytes(ini)).TrimStart('\uFEFF');
        Assert.Equal("[.ShellClassInfo]\r\nIconResource=C:\\mine.ico,3\r\nInfoTip=Later\r\n", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mute_SilencesEveryEvent_AndUnmuteOrResetBringsWindowsSoundsBack(bool viaReset)
    {
        string[] events = [@"AppEvents\Schemes\Apps\.Default\MailBeep", @"AppEvents\Schemes\Apps\Explorer\EmptyRecycleBin"];
        foreach (string ev in events)
        {
            _reg.Write("HKCU", ev + @"\.Default", "", @"%SystemRoot%\media\x.wav", "ExpandString");
            _reg.Write("HKCU", ev + @"\.Current", "", @"C:\custom.wav", "ExpandString");
        }
        string Current(string ev) => (string)_reg.Read("HKCU", ev + @"\.Current", "").Value!;
        var manager = NewManager();

        var mute = manager.ApplyTheme(Theme, Only(o => { o.ApplySounds = true; o.DisableAllSounds = true; }));
        Assert.All(events, ev => Assert.Equal("", Current(ev)));

        manager.RestoreSnapshot(mute.SnapshotId);
        Assert.All(events, ev => Assert.Equal(@"C:\custom.wav", Current(ev)));

        manager.ApplyTheme(Theme, Only(o => { o.ApplySounds = true; o.DisableAllSounds = true; }));
        if (viaReset) manager.ResetToWindowsDefaults();
        else manager.ApplyTheme(Theme, Only(o => o.ApplySounds = true));
        Assert.All(events, ev => Assert.Equal(@"%SystemRoot%\media\x.wav", Current(ev)));
    }

    [Fact]
    public void RestoreSnapshot_KeepsInstalledFiles_SoItCanBeUndone_AndResetRemovesThem()
    {
        var manager = NewManager();
        var apply = manager.ApplyTheme(Theme);
        string ico = _fs.EnumerateFiles(_paths.InstalledIconsDir, "folder.ico", recursive: true)[0];

        Assert.True(manager.RestoreSnapshot(apply.SnapshotId).Succeeded);
        Assert.True(File.Exists(ico));

        Assert.True(manager.ResetToWindowsDefaults().Succeeded);
        Assert.False(File.Exists(ico));
    }

    [Theory]
    [InlineData("cmd.exe", @"System32\cmd.exe")]
    [InlineData("taskmgr.exe", @"System32\taskmgr.exe")]
    [InlineData("services.msc", @"System32\services.msc")]
    [InlineData("notepad", @"System32\notepad.exe")]
    [InlineData("explorer.exe", "explorer.exe")]
    [InlineData("regedit.exe", "regedit.exe")]
    [InlineData("powershell.exe", @"System32\WindowsPowerShell\v1.0\powershell.exe")]
    public void BareProgramNames_ResolveToTheWindowsFolder(string name, string expected)
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Assert.Equal(Path.Combine(windows, expected), SystemPrograms.StartInfo(name).FileName, ignoreCase: true);
    }

    [Fact]
    public void OtherTargets_AreNotChanged_AndUnknownNamesNeverStartInTheWorkingDirectory()
    {
        foreach (string target in new[] { "ms-settings:", @"C:\Apps\a.exe" }) Assert.Equal(target, SystemPrograms.StartInfo(target).FileName);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (string target in new[] { "powershell.exe", "wt.exe", @"shell:AppsFolder\x!App", @"C:\Apps\a.lnk" })
            if (SystemPrograms.Resolve(target) != "wt.exe") Assert.Equal(home, SystemPrograms.StartInfo(target).WorkingDirectory);
        string own = typeof(AuditFixTests).Assembly.Location;
        Assert.Equal(Path.GetDirectoryName(own), SystemPrograms.StartInfo(own).WorkingDirectory);
        Assert.EndsWith("cmd.exe", StartMenuAppCatalog.ProgramPath(@"shell:AppsFolder\{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\cmd.exe"), StringComparison.OrdinalIgnoreCase);
        Assert.Null(StartMenuAppCatalog.ProgramPath("ms-settings:display"));
        var unknown = SystemPrograms.StartInfo("pz-not-real.exe", "/x");
        Assert.Equal(("pz-not-real.exe", "/x", Environment.SystemDirectory), (unknown.FileName, unknown.Arguments, unknown.WorkingDirectory));
    }

    [Theory]
    // User had auto-hide off: on while the dock is open, off again afterwards.
    [InlineData(true, null, false, true, false)]
    [InlineData(false, false, true, false, null)]
    // User had auto-hide on: it stays on.
    [InlineData(true, null, true, true, true)]
    [InlineData(false, true, true, true, null)]
    // Killed while the dock was open: the next run must not take our own setting for the user's.
    [InlineData(true, false, true, true, false)]
    // Never turned on by us: leave the taskbar alone.
    [InlineData(false, null, true, null, null)]
    public void AutoHide_ReturnsToTheUsersOwnSetting(bool turnOn, bool? remembered, bool isOnNow, bool? set, bool? remember)
    {
        Assert.Equal((set, remember), ZeroAura.ThemeEngine.Platform.WindowsShellNotifier.DecideAutoHide(turnOn, remembered, isOnNow));
    }

    [Theory]
    [InlineData(1, 8, -1, true, "Charging")]
    [InlineData(1, 9, -1, true, "Charging")]
    [InlineData(1, 1, -1, false, "Plugged in")]
    [InlineData(1, 0, -1, false, "Plugged in")]
    [InlineData(1, 255, -1, false, "Plugged in")]
    [InlineData(0, 1, 5400, false, "1h 30m")]
    [InlineData(0, 0, -1, false, "On battery")]
    public void Battery_ShowsChargingOnlyForTheChargingFlag(byte ac, byte flag, int left, bool charging, string text)
    {
        Assert.Equal((charging, text), ZeroAura.UI.Shared.Controls.AuraDesktopWidgetWindow.DescribeBattery(ac, flag, left));
    }

    [Fact]
    public async Task GpuReader_DisposedDuringReads_IsSafe_AndReadsZeroAfterwards()
    {
        for (int i = 0; i < 5; i++)
        {
            var reader = new WindowsGpuUsageReader();
            var reads = Enumerable.Range(0, 4).Select(_ => Task.Run(reader.SamplePercent)).ToArray();
            reader.Dispose();
            await Task.WhenAll(reads);
            Assert.Equal(0.0, reader.SamplePercent());
        }
    }

    private static string DockKey(string target) =>
        (string)typeof(ZeroAura.UI.Shared.Controls.AuraFloatingDockWindow)
            .GetMethod("GetNormalizedExeKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [target])!;

    [Fact]
    public void DockKeys_TellStoreAppsApart_AndCacheShortcuts()
    {
        Assert.NotEqual(DockKey(@"shell:AppsFolder\Suite_8wekyb3d8bbwe!Mail"), DockKey(@"shell:AppsFolder\Suite_8wekyb3d8bbwe!Calendar"));
        Assert.Equal("notepad", DockKey(@"C:\Windows\notepad.exe"));
        Assert.True(WindowAppId.IsPackaged("Suite_8wekyb3d8bbwe!Mail"));
        Assert.False(WindowAppId.IsPackaged("Chrome"));
        Assert.Equal("", WindowAppId.Get(IntPtr.Zero, 0));

        string lnk = Path.Combine(_fs.TempRoot, "App.lnk");
        File.WriteAllText(lnk, "not a real shortcut");
        Assert.Equal("app", DockKey(lnk));
        // Locked: a second read from disk would fail, the cached key still answers.
        using (new FileStream(lnk, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Equal("app", DockKey(lnk));
    }
}
