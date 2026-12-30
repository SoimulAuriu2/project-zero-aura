using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;
using ZeroAura.Core.Validation;
using ZeroAura.ThemeEngine.Abstractions;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.ThemeEngine.Services;

/// <summary>
/// Orchestrates validated, transactional theme application with full pre-change backup,
/// automatic rollback on failure, post-apply verification, lossless restoration, and
/// harmonious coexistence with Project Zero (Zero Builder &amp; Zero Control).
/// </summary>
public sealed class ThemeTransactionManager
{
    private readonly IRegistryStore _registry;
    private readonly IFileSystem _fs;
    private readonly IShellNotifier _shell;
    private readonly AuraPaths _paths;
    private readonly ThemeCatalogService _catalog;
    private readonly SnapshotRepository _snapshots;
    private readonly AuraDiagnosticsLogger _logger;
    private bool _stateUnreadable;

    /// <summary>Hold this across a load-change-save of the user state so concurrent saves are not lost.</summary>
    public object StateLock { get; } = new();

    public ThemeTransactionManager(
        IRegistryStore registry,
        IFileSystem fs,
        IShellNotifier shell,
        AuraPaths paths,
        ThemeCatalogService catalog,
        SnapshotRepository snapshots,
        AuraDiagnosticsLogger logger)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public ThemeApplyResult ApplyTheme(
        AuraThemeManifest manifest,
        ThemeApplyOptions? options = null,
        IProgress<ThemeApplyProgress>? progress = null)
    {
        var opts = options ?? new ThemeApplyOptions();
        var result = new ThemeApplyResult { IsDryRun = opts.DryRun };

        progress?.Report(new ThemeApplyProgress(5, "Validating theme", "Checking manifest schema and asset integrity..."));
        var validation = ThemeManifestValidator.Validate(manifest, _catalog.AssetsRoot);
        if (!validation.IsValid)
        {
            result.Errors.AddRange(validation.Errors);
            _logger.Error("Apply", $"Validation failed for '{manifest?.Id}': {string.Join(" | ", validation.Errors)}");
            return result;
        }

        if (opts.DryRun)
        {
            BuildDryRunPlan(manifest, opts, result);
            progress?.Report(new ThemeApplyProgress(100, "Dry run complete", $"{result.PlannedActions.Count} action(s) planned."));
            return result;
        }

        string snapshotId = BuildSnapshotId(manifest.Id);
        var recorder = new TransactionRecorder(_registry, _fs, snapshotId, manifest.Id,
            string.IsNullOrWhiteSpace(opts.Description) ? SnapshotNames.ForOptions(manifest, opts) : opts.Description!,
            _snapshots.Append);
        recorder.Snapshot.PreviousState = AuraJson.Serialize(opts.PreviousState ?? LoadUserState());
        recorder.Snapshot.Sections = SectionsOf(opts);
        result.SnapshotId = snapshotId;

        string appliedMode = manifest.AppearanceMode;
        string appliedAccent = manifest.Palette.AccentPrimary;
        string appliedWallpaper = string.Empty;
        AuraIconMode appliedIconMode = IconPackApplier.ResolveIconMode(manifest, opts);
        string appliedSoundScheme = "ZeroAura";
        AuraTaskbarStyle appliedTaskbarStyle = AuraTaskbarStyle.MinimalTranslucent;
        string appliedCursorScheme = string.Empty;

        try
        {
            if (opts.ApplyAppearance)
            {
                progress?.Report(new ThemeApplyProgress(20, "Applying appearance", "Updating mode, transparency, and accent palette..."));
                AppearanceApplier.Apply(recorder, _registry, manifest, opts, out appliedMode, out appliedAccent);
                result.AppliedSteps.Add($"Appearance ({appliedMode}, accent {appliedAccent})");
            }

            if (opts.ApplyWallpaper)
            {
                progress?.Report(new ThemeApplyProgress(40, "Applying wallpaper", "Staging wallpaper and updating desktop..."));
                appliedWallpaper = WallpaperApplier.Apply(recorder, _registry, _fs, _shell, _paths, _catalog, manifest, opts);
                result.AppliedSteps.Add($"Wallpaper ({Path.GetFileName(appliedWallpaper)})");
            }

            if (opts.ApplyIcons)
            {
                progress?.Report(new ThemeApplyProgress(60, "Configuring icons", $"Applying icon mode: {appliedIconMode}..."));
                IconPackApplier.Apply(recorder, _registry, _fs, _shell, _paths, _catalog, manifest, opts, out appliedIconMode);
                result.AppliedSteps.Add($"Icons ({appliedIconMode})");
            }

            if (opts.ApplySounds)
            {
                progress?.Report(new ThemeApplyProgress(75, "Configuring sound scheme", "Staging original PCM audio events..."));
                appliedSoundScheme = SoundSchemeApplier.Apply(recorder, _registry, _fs, _paths, _catalog, manifest, opts);
                result.AppliedSteps.Add($"Sounds ({appliedSoundScheme})");
            }

            if (opts.ApplyTaskbarPreferences)
            {
                progress?.Report(new ThemeApplyProgress(84, "Updating taskbar preferences", "Applying supported per-user layout preferences..."));
                appliedTaskbarStyle = TaskbarPreferenceApplier.Apply(recorder, manifest, opts);
                result.AppliedSteps.Add($"Taskbar ({appliedTaskbarStyle})");
            }

            if (opts.ApplyCursors)
            {
                progress?.Report(new ThemeApplyProgress(88, "Applying mouse cursors", "Staging cursor pack and refreshing pointer..."));
                appliedCursorScheme = CursorApplier.Apply(recorder, _registry, _fs, _shell, _paths, _catalog, manifest, opts);
                result.AppliedSteps.Add($"Cursors ({appliedCursorScheme})");
            }

            // Persist snapshot journal BEFORE broadcasting final shell refresh
            result.SnapshotPath = _snapshots.Save(recorder.Snapshot);
            _snapshots.PruneOldSnapshots(25);

            lock (StateLock)
            {
                var state = LoadUserState();
                if (opts.ApplyAppearance)
                {
                    state.ActiveThemeId = manifest.Id;
                    state.ActiveAppearanceMode = appliedMode;
                    state.ActiveAccentHex = appliedAccent;
                }
                if (!string.IsNullOrEmpty(appliedWallpaper))
                {
                    // Keep the original path for built-in and own wallpapers so the app can show which one is active after a restart.
                    string source = WallpaperApplier.ResolveWallpaperSource(_fs, _catalog, manifest, opts);
                    bool bundled = source.StartsWith(Path.Combine(_catalog.AssetsRoot, "wallpapers"), StringComparison.OrdinalIgnoreCase)
                        || source.StartsWith(_paths.UserWallpapersDir, StringComparison.OrdinalIgnoreCase);
                    state.ActiveWallpaperPath = bundled ? source : appliedWallpaper;
                }
                if (opts.ApplyIcons) state.ActiveIconMode = appliedIconMode.ToString();
                if (opts.ApplyIcons && !string.IsNullOrWhiteSpace(opts.IconTintHexOverride)) state.ActiveIconTintHex = opts.IconTintHexOverride!;
                if (opts.ApplySounds) state.ActiveSoundScheme = appliedSoundScheme;
                if (opts.ApplyTaskbarPreferences) state.ActiveTaskbarStyle = appliedTaskbarStyle.ToString();
                if (opts.ApplyTaskbarPreferences && opts.TaskbarConfigOverride != null)
                {
                    state.TaskbarHideSearch = opts.TaskbarConfigOverride.HideSearch;
                    state.TaskbarHideTaskView = opts.TaskbarConfigOverride.HideTaskView;
                    state.TaskbarHideWidgets = opts.TaskbarConfigOverride.HideWidgets;
                }
                if (!string.IsNullOrEmpty(appliedCursorScheme)) state.ActiveCursorScheme = appliedCursorScheme;
                if (!string.IsNullOrWhiteSpace(opts.FontFamilyOverride)) state.PreferredFontFamily = opts.FontFamilyOverride!;
                state.LastSnapshotId = snapshotId;
                state.UpdatedUtc = DateTimeOffset.UtcNow.ToString("O");
                SaveUserState(state);
            }

            progress?.Report(new ThemeApplyProgress(92, "Refreshing shell", "Notifying Windows of appearance changes..."));
            _shell.BroadcastSettingChange("ImmersiveColorSet");
            _shell.BroadcastSettingChange("Policy");
            if (opts.ApplyTaskbarPreferences)
            {
                _shell.BroadcastSettingChange("TraySettings");
            }
            if (opts.ApplyIcons)
            {
                _shell.NotifyShellIconsChanged(rebuildCache: true, restartExplorer: opts.RestartExplorerForIcons || (opts.ApplyTaskbarPreferences && opts.RestartExplorerForTaskbar));
            }
            else if (opts.ApplyTaskbarPreferences)
            {
                _shell.NotifyShellIconsChanged(rebuildCache: false, restartExplorer: opts.RestartExplorerForTaskbar);
            }
            if (opts.ApplyTaskbarPreferences && opts.TaskbarConfigOverride != null)
            {
                bool shouldAutoHide = opts.TaskbarConfigOverride.FloatingDockEnabled && opts.TaskbarConfigOverride.AutoHideNativeTaskbar;
                _shell.SetTaskbarAutoHide(shouldAutoHide);
            }

            progress?.Report(new ThemeApplyProgress(97, "Verifying", "Confirming written values and assets..."));
            result.Verified = VerifyAppliedState(opts, appliedMode, appliedWallpaper);
            result.Warnings.AddRange(recorder.Snapshot.Warnings);
            foreach (string warning in recorder.Snapshot.Warnings) _logger.Warning("Apply", warning);
            result.Succeeded = true;
            _logger.Info("Apply", $"Applied '{manifest.Id}' (snapshot {snapshotId}, verified={result.Verified}, warnings={result.Warnings.Count}).");
            progress?.Report(new ThemeApplyProgress(100, "Complete", $"{manifest.Name} is active."));
            return result;
        }
        catch (Exception ex)
        {
            _logger.Error("Apply", $"Error applying '{manifest.Id}': {ex.Message}. Initiating automatic rollback.");
            var rollbackRes = ReplayRollback(recorder.Snapshot);
            result.RolledBack = rollbackRes.Succeeded;
            // Undone completely before the record was finished, so there is nothing to offer in the restore list.
            if (rollbackRes.Succeeded && string.IsNullOrEmpty(result.SnapshotPath)) _snapshots.Delete(snapshotId);
            result.Errors.Add(ex.Message);
            result.Warnings.AddRange(recorder.Snapshot.Warnings);
            result.Warnings.AddRange(rollbackRes.Warnings);
            if (!rollbackRes.Succeeded)
            {
                result.Errors.AddRange(rollbackRes.Errors);
            }
            return result;
        }
    }

    public RestoreResult RestoreLatestSnapshot()
    {
        var all = _snapshots.ListSnapshots();
        if (all.Count == 0)
        {
            return new RestoreResult
            {
                Succeeded = false,
                Errors = { "No restoration snapshots found." }
            };
        }

        return RestoreSnapshot(all[0].SnapshotId);
    }

    public RestoreResult RestoreSnapshot(string snapshotId)
    {
        // Newest first. Each snapshot only knows what its own change replaced, so going back to an older one
        // means undoing every later change too.
        var all = _snapshots.ListSnapshots().ToList();
        int target = all.FindIndex(s => s.SnapshotId == snapshotId);
        if (target < 0)
        {
            return new RestoreResult
            {
                Succeeded = false,
                Errors = { $"Snapshot '{snapshotId}' could not be found." }
            };
        }

        var chain = all.Take(target + 1).ToList();
        var snapshot = chain[target];
        string name = SnapshotNames.For(snapshot);
        _logger.Info("Restore", $"Undoing {chain.Count} change(s), back to before '{name}' ({snapshotId}).");

        // The restore is a change like any other, so it can be undone as well.
        string undoId = BuildSnapshotId("restore");
        var undo = new TransactionRecorder(_registry, _fs, undoId, snapshot.ThemeId, SnapshotNames.ForRestore(snapshot));
        undo.Snapshot.PreviousState = AuraJson.Serialize(LoadUserState());
        undo.Snapshot.Sections = AllSections.ToList();
        foreach (var s in chain) undo.CaptureCurrent(s);
        _snapshots.Save(undo.Snapshot); // before anything changes, so an interrupted restore can be undone

        var res = new RestoreResult { Succeeded = true };
        foreach (var s in chain)
        {
            var one = ReplayRollback(s, keepInstalledFiles: true, refreshScreen: false);
            res.Succeeded &= one.Succeeded;
            res.RestoredRegistryValues += one.RestoredRegistryValues;
            res.DeletedRegistryValues += one.DeletedRegistryValues;
            res.RemovedZeroAuraFiles += one.RemovedZeroAuraFiles;
            res.RestoredOriginalFiles += one.RestoredOriginalFiles;
            res.Warnings.AddRange(one.Warnings.Except(res.Warnings).ToList());
            res.Errors.AddRange(one.Errors.Except(res.Errors).ToList());
        }
        RefreshScreen(chain, res);
        undo.FinishCapture();
        _snapshots.Save(undo.Snapshot);
        _snapshots.PruneOldSnapshots(25);

        AuraUserState state;
        lock (StateLock)
        {
            state = LoadUserState();
            foreach (var s in chain)
            {
                if (s.PreviousState != null) CopySections(AuraJson.Deserialize<AuraUserState>(s.PreviousState), state, s.Sections ?? AllSections.ToList());
            }
            if (snapshot.PreviousState == null) ReadStateFromWindows(state);
            state.LastSnapshotId = undoId;
            state.UpdatedUtc = DateTimeOffset.UtcNow.ToString("O");
            SaveUserState(state);
        }

        bool icons = chain.Any(s => s.RegistryBackups.Any(b => b.KeyPath.EndsWith("DefaultIcon", StringComparison.OrdinalIgnoreCase)));
        _shell.BroadcastSettingChange("ImmersiveColorSet");
        _shell.BroadcastSettingChange("Policy");
        if (chain.Any(s => s.RegistryBackups.Any(b => b.KeyPath == TaskbarPreferenceApplier.ExplorerAdvancedKey)))
        {
            _shell.BroadcastSettingChange("TraySettings");
            _shell.SetTaskbarAutoHide(state.FloatingDockEnabled && state.ReplaceNativeTaskbar != false);
        }
        _shell.NotifyShellIconsChanged(rebuildCache: icons, restartExplorer: false);

        foreach (string warning in res.Warnings) _logger.Warning("Restore", warning);
        foreach (string error in res.Errors) _logger.Error("Restore", error);
        return res;
    }

    private const string Appearance = "Appearance", Wallpaper = "Wallpaper", Icons = "Icons", Sounds = "Sounds",
        Taskbar = "Taskbar", Cursors = "Cursors", Layout = "Layout";
    private static readonly string[] AllSections = { Appearance, Wallpaper, Icons, Sounds, Taskbar, Cursors, Layout };

    public static List<string> SectionsOf(ThemeApplyOptions o) => new[]
    {
        (o.ApplyAppearance, Appearance), (o.ApplyWallpaper, Wallpaper), (o.ApplyIcons, Icons), (o.ApplySounds, Sounds),
        (o.ApplyTaskbarPreferences, Taskbar), (o.ApplyCursors, Cursors), (o.ChangesLayout, Layout)
    }.Where(s => s.Item1).Select(s => s.Item2).ToList();

    public static void CopySections(AuraUserState from, AuraUserState to, ICollection<string> sections)
    {
        if (sections.Contains(Appearance))
        {
            to.ActiveThemeId = from.ActiveThemeId;
            to.ActiveAppearanceMode = from.ActiveAppearanceMode;
            to.ActiveAccentHex = from.ActiveAccentHex;
        }
        if (sections.Contains(Wallpaper)) to.ActiveWallpaperPath = from.ActiveWallpaperPath;
        if (sections.Contains(Icons))
        {
            to.ActiveIconMode = from.ActiveIconMode;
            to.ActiveIconTintHex = from.ActiveIconTintHex;
        }
        if (sections.Contains(Sounds)) to.ActiveSoundScheme = from.ActiveSoundScheme;
        if (sections.Contains(Cursors)) to.ActiveCursorScheme = from.ActiveCursorScheme;
        if (sections.Contains(Taskbar))
        {
            to.ActiveTaskbarStyle = from.ActiveTaskbarStyle;
            to.TaskbarHideSearch = from.TaskbarHideSearch;
            to.TaskbarHideTaskView = from.TaskbarHideTaskView;
            to.TaskbarHideWidgets = from.TaskbarHideWidgets;
            to.FloatingDockEnabled = from.FloatingDockEnabled;
            to.ReplaceNativeTaskbar = from.ReplaceNativeTaskbar;
        }
        if (sections.Contains(Layout))
        {
            to.Widgets = from.Widgets;
            to.PinnedDockApps = from.PinnedDockApps;
            to.PreferredFontFamily = from.PreferredFontFamily;
            to.WallpaperTransition = from.WallpaperTransition;
            to.ReducedMotion = from.ReducedMotion;
            to.ReducedTransparency = from.ReducedTransparency;
        }
    }

    /// <summary>For snapshots without saved settings: shows what Windows has now instead of the undone choice.</summary>
    private void ReadStateFromWindows(AuraUserState state)
    {
        if (_registry.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme").Value is int light)
        {
            string mode = light == 1 ? nameof(AuraAppearanceMode.Light) : nameof(AuraAppearanceMode.Dark);
            if (state.ActiveAppearanceMode != mode)
            {
                state.ActiveAppearanceMode = mode;
                state.ActiveThemeId = light == 1 ? "aura-light" : "aura-dark";
                state.ActiveAccentHex = string.Empty; // the theme's own
            }
        }
        if (_registry.Read("HKCU", WallpaperApplier.DesktopKey, "WallPaper").Value is string wall && wall.Length > 0) state.ActiveWallpaperPath = wall;
        string? owner = _registry.Read("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.ActiveIconOwnerValue).Value as string;
        state.ActiveIconMode = owner switch
        {
            "ProjectZero" => nameof(AuraIconMode.ProjectZeroSync),
            "ZeroAura" or "Mixed" => owner,
            _ => nameof(AuraIconMode.WindowsDefault)
        };
    }

    public RestoreResult ResetToWindowsDefaults(bool restartExplorer = false)
    {
        var result = new RestoreResult();
        string snapshotId = BuildSnapshotId("before-reset");
        var recorder = new TransactionRecorder(_registry, _fs, snapshotId, "windows-default", "Reset to stock Windows", _snapshots.Append);
        bool settingsWritten = false;
        recorder.Snapshot.PreviousState = AuraJson.Serialize(LoadUserState());
        recorder.Snapshot.Sections = AllSections.ToList();

        try
        {
            // 1. Restore stock per-user Windows 11 Light mode & transparency
            recorder.WriteRegistry("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme", 1, "DWord");
            recorder.WriteRegistry("HKCU", AppearanceApplier.PersonalizeKey, "SystemUsesLightTheme", 1, "DWord");
            recorder.WriteRegistry("HKCU", AppearanceApplier.PersonalizeKey, "EnableTransparency", 1, "DWord");
            recorder.WriteRegistry("HKCU", AppearanceApplier.PersonalizeKey, "ColorPrevalence", 0, "DWord");

            // 2. Restore Windows 11 default accent (#0078D4)
            const string stockAccent = "#0078D4";
            if (AccentPaletteBuilder.TryHexToAbgrDword(stockAccent, out int abgr) &&
                AccentPaletteBuilder.TryHexToArgbDword(stockAccent, out int argb) &&
                AccentPaletteBuilder.TryBuildAccentPaletteBytes(stockAccent, out byte[] palette))
            {
                recorder.WriteRegistry("HKCU", AppearanceApplier.DwmKey, "AccentColor", abgr, "DWord");
                recorder.WriteRegistry("HKCU", AppearanceApplier.DwmKey, "ColorizationColor", argb, "DWord");
                recorder.WriteRegistry("HKCU", AppearanceApplier.DwmKey, "ColorizationAfterglow", argb, "DWord");
                recorder.WriteRegistry("HKCU", AppearanceApplier.ExplorerAccentKey, "AccentColorMenu", abgr, "DWord");
                recorder.WriteRegistry("HKCU", AppearanceApplier.ExplorerAccentKey, "StartColorMenu", abgr, "DWord");
                recorder.WriteRegistry("HKCU", AppearanceApplier.ExplorerAccentKey, "AccentPalette", palette, "Binary");
            }

            // 3. Restore stock Windows 11 wallpaper (if present on disk)
            string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string stockWallpaper = Path.Combine(windowsDir, "Web", "Wallpaper", "Windows", "img0.jpg");
            if (!string.IsNullOrWhiteSpace(windowsDir) && _fs.FileExists(stockWallpaper))
            {
                recorder.WriteRegistry("HKCU", WallpaperApplier.DesktopKey, "WallpaperStyle", "10", "String");
                recorder.WriteRegistry("HKCU", WallpaperApplier.DesktopKey, "TileWallpaper", "0", "String");
                recorder.WriteRegistry("HKCU", WallpaperApplier.DesktopKey, "WallPaper", stockWallpaper, "String");
                try
                {
                    string appData = _fs.GetSpecialFolderPath(Environment.SpecialFolder.ApplicationData);
                    if (!string.IsNullOrWhiteSpace(appData))
                    {
                        string transcoded = Path.Combine(appData, @"Microsoft\Windows\Themes\TranscodedWallpaper");
                        if (_fs.FileExists(transcoded)) _fs.DeleteFile(transcoded);
                    }
                }
                catch { }
                _shell.SetDesktopWallpaper(stockWallpaper);
            }

            // 4. Remove Zero Aura-owned icon overrides & clean user folder desktop.ini entries
            IconPackApplier.RemoveOwnedOverrides(recorder, _registry);
            IconPackApplier.CleanOwnedUserFolderDesktopIni(recorder, _fs, _shell, _paths);
            recorder.WriteRegistry("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.ActiveIconOwnerValue, "WindowsDefault", "String");

            // 5. Restore stock cursors
            CursorApplier.Apply(
                recorder,
                _registry,
                _fs,
                _shell,
                _paths,
                _catalog,
                new AuraThemeManifest(),
                new ThemeApplyOptions { CursorSchemeOverride = "WindowsDefault" });

            // 6. Restore stock sound scheme
            SoundSchemeApplier.RestoreWindowsDefaultScheme(recorder, _registry);

            // 7. Restore stock Windows 11 taskbar defaults
            recorder.WriteRegistry("HKCU", TaskbarPreferenceApplier.ExplorerAdvancedKey, "TaskbarAl", 1, "DWord");
            recorder.WriteRegistry("HKCU", TaskbarPreferenceApplier.ExplorerAdvancedKey, "ShowTaskViewButton", 1, "DWord");
            TaskbarPreferenceApplier.WriteWidgetsButton(recorder, 1);
            recorder.WriteRegistry("HKCU", TaskbarPreferenceApplier.ExplorerAdvancedKey, "TaskbarMn", 0, "DWord");
            recorder.WriteRegistry("HKCU", TaskbarPreferenceApplier.SearchKey, "SearchboxTaskbarMode", 2, "DWord");
            recorder.WriteRegistry("HKCU", ProjectZeroSyncService.HarmonyRegKey, ProjectZeroSyncService.TaskbarStyleValue, nameof(AuraTaskbarStyle.Classic), "String");

            _snapshots.Save(recorder.Snapshot);
            settingsWritten = true;

            // 8. Remove only files strictly inside Zero Aura managed InstalledRootDir.
            // Keep the icons while system-wide entries still use them, or Explorer folders lose their icons.
            bool keepIcons = IconPackApplier.HasOwnedShellIcons(_registry);
            if (keepIcons)
            {
                result.Warnings.Add("System-wide folder icons were not removed because administrator approval is needed. Run Reset again and approve the prompt.");
            }
            if (_fs.DirectoryExists(_paths.InstalledRootDir))
            {
                foreach (string file in _fs.EnumerateFiles(_paths.InstalledRootDir, "*", recursive: true))
                {
                    if (keepIcons && IsInstalledIcon(file)) continue;
                    if (_paths.IsManagedPath(file))
                    {
                        try
                        {
                            _fs.DeleteFile(file);
                            result.RemovedZeroAuraFiles++;
                        }
                        catch (Exception ex)
                        {
                            result.Warnings.Add($"Could not remove '{file}': {ex.Message}");
                        }
                    }
                }
            }

            result.RestoredRegistryValues = recorder.Snapshot.RegistryBackups.Count;
            _shell.SetNativeTaskbarVisible(true);
            _shell.SetTaskbarAutoHide(false);
            _shell.BroadcastSettingChange("ImmersiveColorSet");
            _shell.BroadcastSettingChange("TraySettings");
            _shell.NotifyShellIconsChanged(rebuildCache: true, restartExplorer: restartExplorer);

            lock (StateLock)
            {
                var state = LoadUserState();
                state.ActiveThemeId = "windows-default";
                state.ActiveAppearanceMode = nameof(AuraAppearanceMode.Light);
                state.ActiveAccentHex = stockAccent;
                state.ActiveWallpaperPath = _fs.FileExists(stockWallpaper) ? stockWallpaper : string.Empty;
                state.ActiveIconMode = nameof(AuraIconMode.WindowsDefault);
                state.ActiveIconTintHex = "Default";
                state.ActiveCursorScheme = "WindowsDefault";
                state.ActiveSoundScheme = ".Default";
                state.ActiveTaskbarStyle = nameof(AuraTaskbarStyle.Classic);
                state.TaskbarHideSearch = false;
                state.TaskbarHideTaskView = false;
                state.TaskbarHideWidgets = false;
                state.FloatingDockEnabled = false;
                state.Widgets ??= new AuraWidgetConfig();
                state.Widgets.Enabled = false;
                state.LastSnapshotId = snapshotId;
                state.UpdatedUtc = DateTimeOffset.UtcNow.ToString("O");
                SaveUserState(state);
            }

            result.Warnings.AddRange(recorder.Snapshot.Warnings);
            foreach (string warning in result.Warnings) _logger.Warning("Reset", warning);
            result.Succeeded = true;
            _logger.Info("Reset", $"Reset ZERO AURA personalization to Windows defaults (removed {result.RemovedZeroAuraFiles} managed files).");
        }
        catch (Exception ex)
        {
            result.Succeeded = false;
            result.Errors.Add(ex.Message);
            _logger.Error("Reset", $"Reset failed: {ex.Message}");
            // Only before the managed files are deleted: afterwards the old values would point at nothing.
            if (!settingsWritten)
            {
                var back = ReplayRollback(recorder.Snapshot);
                result.Warnings.AddRange(back.Warnings);
                result.Errors.AddRange(back.Errors);
                if (back.Succeeded) _snapshots.Delete(snapshotId);
            }
        }

        return result;
    }

    public AuraUserState LoadUserState()
    {
        lock (StateLock)
        {
            bool busy = false;
            var state = TryReadState(_paths.StateFilePath, isMain: true, ref busy)
                ?? TryReadState(StateBackupPath, isMain: false, ref busy);
            // The file may be fine but locked: saving defaults over it would wipe the user's pins and widgets.
            if (state == null && busy) _stateUnreadable = true;
            return state ?? new AuraUserState();
        }
    }

    public void SaveUserState(AuraUserState state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        lock (StateLock)
        {
            if (_stateUnreadable)
            {
                _logger.Warning("State", "Settings were not saved because the existing settings file could not be read. Restart ZERO AURA to try again.");
                return;
            }

            try
            {
                RetryWhileBusy(() =>
                {
                    _fs.ReplaceAllText(_paths.StateFilePath, AuraJson.Serialize(state), StateBackupPath);
                    return true;
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.Error("State", $"Settings could not be saved: {ex.Message}");
            }
        }
    }

    private string StateBackupPath => _paths.StateFilePath + ".bak";

    private AuraUserState? TryReadState(string path, bool isMain, ref bool busy)
    {
        if (!_fs.FileExists(path)) return null;
        try
        {
            string json = RetryWhileBusy(() => _fs.ReadAllText(path));
            try
            {
                return AuraJson.Deserialize<AuraUserState>(json);
            }
            catch (Exception ex)
            {
                _logger.Error("State", $"Settings file '{path}' is damaged: {ex.Message}");
                if (isMain)
                {
                    // Move it aside so the next save cannot rotate the damaged file over the good backup.
                    _fs.CopyFile(path, path + ".corrupt", overwrite: true);
                    _fs.DeleteFile(path);
                }
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            busy = true;
            _logger.Error("State", $"Settings file '{path}' could not be read: {ex.Message}");
            return null;
        }
    }

    private static T RetryWhileBusy<T>(Func<T> action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(40);
            }
        }
    }

    private bool IsInstalledIcon(string path) =>
        path.StartsWith(_paths.InstalledIconsDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private RestoreResult ReplayRollback(RestorationSnapshot snapshot, bool keepInstalledFiles = false, bool refreshScreen = true)
    {
        var result = new RestoreResult { Succeeded = true };

        // 1. Replay registry entries in reverse order
        for (int i = snapshot.RegistryBackups.Count - 1; i >= 0; i--)
        {
            var entry = snapshot.RegistryBackups[i];
            try
            {
                var now = _registry.Read(entry.Hive, entry.KeyPath, entry.ValueName);
                if (entry.Existed == now.Exists && (!now.Exists || RegistryValueCodec.Encode(now.Value, now.ValueKind) == entry.PreviousValue)) continue;
                if (entry.Hive == "HKLM" && !_registry.CanWriteHive("HKLM"))
                {
                    if (!result.Warnings.Contains(NeedsAdmin)) result.Warnings.Add(NeedsAdmin);
                    continue;
                }
                if (entry.Existed)
                {
                    object decoded = RegistryValueCodec.Decode(entry.PreviousValue, entry.ValueKind);
                    _registry.Write(entry.Hive, entry.KeyPath, entry.ValueName, decoded, entry.ValueKind);
                    result.RestoredRegistryValues++;
                }
                else
                {
                    _registry.DeleteValue(entry.Hive, entry.KeyPath, entry.ValueName);
                    result.DeletedRegistryValues++;
                }
            }
            catch (Exception ex)
            {
                result.Succeeded = false;
                result.Errors.Add($"Registry restore failed for '{entry.Hive}\\{entry.KeyPath}\\{entry.ValueName}': {ex.Message}");
            }
        }

        // 2. Replay installed files in reverse order — strictly protect user-modified files!
        bool hasSystemIcons = IconPackApplier.HasOwnedShellIcons(_registry);
        bool keptIcons = false;
        for (int i = snapshot.InstalledFiles.Count - 1; i >= 0; i--)
        {
            var record = snapshot.InstalledFiles[i];
            try
            {
                if (record.PreviousContentBase64 != null)
                {
                    byte[] originalBytes = Convert.FromBase64String(record.PreviousContentBase64);
                    if (_fs.FileExists(record.DestinationPath))
                    {
                        try { _fs.SetFileAttributes(record.DestinationPath, FileAttributes.Normal); } catch { }
                    }
                    _fs.WriteAllBytes(record.DestinationPath, originalBytes);
                    if (Path.GetFileName(record.DestinationPath).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    {
                        try { _fs.SetFileAttributes(record.DestinationPath, FileAttributes.Hidden | FileAttributes.System); } catch { }
                    }
                    result.RestoredOriginalFiles++;
                }
                else if (record.CreatedByZeroAura && _fs.FileExists(record.DestinationPath))
                {
                    // Undoing a restore needs these files again; Reset removes them.
                    if (keepInstalledFiles && _paths.IsManagedPath(record.DestinationPath)) continue;
                    if (hasSystemIcons && IsInstalledIcon(record.DestinationPath))
                    {
                        keptIcons = true;
                        continue;
                    }

                    bool inManagedDir = _paths.IsManagedPath(record.DestinationPath);
                    bool hashMatches = !string.IsNullOrEmpty(record.Sha256)
                        && string.Equals(_fs.ComputeSha256(record.DestinationPath), record.Sha256, StringComparison.OrdinalIgnoreCase);

                    if (inManagedDir || hashMatches)
                    {
                        _fs.DeleteFile(record.DestinationPath);
                        result.RemovedZeroAuraFiles++;
                    }
                    else
                    {
                        result.Warnings.Add($"Preserved modified file '{record.DestinationPath}' because its contents changed after ZERO AURA installed it.");
                    }
                }
            }
            catch (Exception ex)
            {
                result.Succeeded = false;
                result.Errors.Add($"File restore failed for '{record.DestinationPath}': {ex.Message}");
            }
        }
        if (keptIcons)
        {
            result.Warnings.Add("Icon files were kept because system-wide folder icons still use them.");
        }

        if (refreshScreen) RefreshScreen(new[] { snapshot }, result);
        return result;
    }

    private const string NeedsAdmin = "System-wide icons or the lock screen were left as they are because they need administrator rights.";

    /// <summary>Registry values alone do not change what is on screen.</summary>
    private void RefreshScreen(IReadOnlyCollection<RestorationSnapshot> snapshots, RestoreResult result)
    {
        var backups = snapshots.SelectMany(s => s.RegistryBackups).ToList();
        if (backups.Any(b => b.KeyPath == WallpaperApplier.DesktopKey && b.ValueName == "WallPaper"))
        {
            string wallpaper = Environment.ExpandEnvironmentVariables(
                _registry.Read("HKCU", WallpaperApplier.DesktopKey, "WallPaper").Value as string ?? string.Empty);
            if (wallpaper.Length > 0 && !_fs.FileExists(wallpaper))
            {
                result.Warnings.Add($"The previous wallpaper '{wallpaper}' no longer exists.");
            }
            else if (!_shell.SetDesktopWallpaper(wallpaper))
            {
                result.Warnings.Add($"Windows did not accept the previous wallpaper '{wallpaper}'.");
            }
        }
        if (backups.Any(b => b.KeyPath == CursorApplier.CursorsKey))
        {
            _shell.RefreshCursors();
        }
    }

    private bool VerifyAppliedState(ThemeApplyOptions opts, string expectedMode, string appliedWallpaper)
    {
        bool ok = true;

        if (opts.ApplyAppearance)
        {
            var rec = _registry.Read("HKCU", AppearanceApplier.PersonalizeKey, "AppsUseLightTheme");
            int expected = string.Equals(expectedMode, nameof(AuraAppearanceMode.Light), StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if (!rec.Exists || !(rec.Value is int actual) || actual != expected)
            {
                ok = false;
            }
        }

        if (opts.ApplyWallpaper && !string.IsNullOrEmpty(appliedWallpaper))
        {
            if (!_fs.FileExists(appliedWallpaper))
            {
                ok = false;
            }
            else
            {
                var wpRec = _registry.Read("HKCU", WallpaperApplier.DesktopKey, "WallPaper");
                if (!wpRec.Exists || !string.Equals(wpRec.Value as string, appliedWallpaper, StringComparison.OrdinalIgnoreCase))
                {
                    ok = false;
                }
            }
        }

        return ok;
    }

    private void BuildDryRunPlan(AuraThemeManifest manifest, ThemeApplyOptions opts, ThemeApplyResult result)
    {
        if (opts.ApplyAppearance)
        {
            var mode = AppearanceApplier.ResolveMode(manifest.AppearanceMode, opts.AppearanceModeOverride, _registry);
            string accent = !string.IsNullOrWhiteSpace(opts.AccentHexOverride) ? opts.AccentHexOverride! : manifest.Palette.AccentPrimary;
            result.PlannedActions.Add($"Set appearance to {mode} with accent {accent}.");
        }
        if (opts.ApplyWallpaper)
        {
            string wp = WallpaperApplier.ResolveWallpaperSource(_fs, _catalog, manifest, opts);
            result.PlannedActions.Add($"Stage and apply desktop wallpaper '{Path.GetFileName(wp)}'.");
            if (opts.ApplyLockScreen)
            {
                result.PlannedActions.Add("Apply lock screen artwork via PersonalizationCSP (requires Administrator).");
            }
        }
        if (opts.ApplyIcons)
        {
            var mode = IconPackApplier.ResolveIconMode(manifest, opts);
            result.PlannedActions.Add($"Configure icon mode: {mode}.");
        }
        if (opts.ApplySounds)
        {
            result.PlannedActions.Add(opts.DisableAllSounds ? "Disable system sound scheme." : "Register and activate Zero Aura sound scheme.");
        }
        if (opts.ApplyTaskbarPreferences)
        {
            result.PlannedActions.Add("Apply supported per-user taskbar alignment preference.");
        }
    }

    private static string BuildSnapshotId(string themeId)
    {
        string safePrefix = new string(themeId.Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
        if (safePrefix.Length > 24) safePrefix = safePrefix.Substring(0, 24);
        return $"snap-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss-fff}-{safePrefix}";
    }
}
