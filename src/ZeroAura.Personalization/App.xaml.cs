using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using ZeroAura.Personalization.Helpers;
using ZeroAura.Personalization.ViewModels;
using ZeroAura.ThemeEngine.Platform;
using ZeroAura.ThemeEngine.Services;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Personalization;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\ZeroAuraPersonalization_SingleInstance";
    private const string ShowWindowEventName = @"Local\ZeroAuraPersonalization_ShowWindow";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private CancellationTokenSource? _listenCts;
    private AuraDiagnosticsLogger? _logger;
    private const string AfterCrashArgument = "--after-crash";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string? captureDir = null;
        bool startInTray = false;
        for (int i = 0; i < e.Args.Length; i++)
        {
            if (string.Equals(e.Args[i], "--capture-demo", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                captureDir = e.Args[i + 1];
            }
            else if (string.Equals(e.Args[i], "--tray", StringComparison.OrdinalIgnoreCase))
            {
                startInTray = true;
            }
        }

        int finish = Array.IndexOf(e.Args, AppUpdater.FinishArgument);
        if (finish >= 0 && e.Args.Length > finish + 2 && int.TryParse(e.Args[finish + 2], out int oldPid))
        {
            string? error = AppUpdater.Finish(e.Args[finish + 1], oldPid);
            if (error != null) MessageBox.Show($"The update was not installed, so your current version was kept.\n\n{error}", "ZERO AURA", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(0);
            return;
        }

        bool isCapture = !string.IsNullOrWhiteSpace(captureDir);
        bool restoreTaskbarOnly = false;
        string? applyShellIconsDir = null;
        bool clearShellIcons = false;
        for (int i = 0; i < e.Args.Length; i++)
        {
            if (string.Equals(e.Args[i], "--restore-taskbar", StringComparison.OrdinalIgnoreCase))
            {
                restoreTaskbarOnly = true;
            }
            else if (string.Equals(e.Args[i], "--apply-shell-icons", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                applyShellIconsDir = e.Args[i + 1];
            }
            else if (string.Equals(e.Args[i], "--clear-shell-icons", StringComparison.OrdinalIgnoreCase))
            {
                clearShellIcons = true;
            }
        }

        if (!string.IsNullOrWhiteSpace(applyShellIconsDir) || clearShellIcons)
        {
            // The administrator helper: the exit code tells the app that started it whether this worked.
            try
            {
                if (clearShellIcons) ZeroAura.ThemeEngine.Appliers.IconPackApplier.ClearOwnedShellIconsHklmDirect();
                else ZeroAura.ThemeEngine.Appliers.IconPackApplier.ApplyShellIconsHklmDirect(applyShellIconsDir!);
                new WindowsShellNotifier().NotifyShellIconsChanged(rebuildCache: true, restartExplorer: true);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                new AuraDiagnosticsLogger(new WindowsFileSystem(), new AuraPaths()).Error("Shell icons", ex.ToString());
                Shutdown(1);
            }
            return;
        }

        if (restoreTaskbarOnly)
        {
            WindowsShellNotifier.RestoreNativeTaskbarStatic();
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            if (!args.Handled)
            {
                WindowsShellNotifier.RestoreNativeTaskbarIfHidden();
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            WindowsShellNotifier.RestoreNativeTaskbarIfHidden();
            if (!isCapture) LogAndRestart(args.ExceptionObject);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _logger?.Error("Background task", args.Exception.ToString());
            args.SetObserved();
        };
        SystemEvents.SessionEnding += OnSessionEnding;

        if (!isCapture)
        {
            bool createdNew;
            _instanceMutex = new Mutex(true, SingleInstanceMutexName, out createdNew);
            if (!createdNew && !(Array.IndexOf(e.Args, AfterCrashArgument) >= 0 && WaitForCrashedInstance(_instanceMutex)))
            {
                try
                {
                    using var existing = EventWaitHandle.OpenExisting(ShowWindowEventName);
                    existing.Set();
                }
                catch { }
                Shutdown(0);
                return;
            }

            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
        }

        string assetsRoot = AssetLocator.FindAssetsRoot();
        var paths = new AuraPaths();
        var registry = new WindowsRegistryStore();
        var fs = new WindowsFileSystem();
        var shell = new WindowsShellNotifier();
        var catalog = new ThemeCatalogService(fs, assetsRoot, paths);
        var snapshots = new SnapshotRepository(fs, paths);
        var logger = _logger = new AuraDiagnosticsLogger(fs, paths);
        if (!isCapture)
        {
            HandledErrorLog.Start(logger);
            AppUpdater.CleanUp(paths.UpdatesDir);
        }
        var sync = new ProjectZeroSyncService(registry, fs, shell, paths);
        var manager = new ThemeTransactionManager(registry, fs, shell, paths, catalog, snapshots, logger);
        var presets = new PresetService(paths, assetsRoot);

        var vm = new PersonalizationViewModel(manager, catalog, sync, snapshots, logger, paths, presets, deferLists: startInTray);
        var window = new MainWindow(vm, isDemoCapture: isCapture);
        // Written off the UI thread: the log is rewritten as a whole.
        window.StartMenuReport = (wrong, line) => System.Threading.Tasks.Task.Run(() =>
        {
            if (wrong) logger.Warning("StartMenu", line);
            else logger.Info("StartMenu", line);
        });

        AuraThemeManager.ApplyTheme(
            Resources,
            vm.SelectedTheme?.Id ?? "aura-dark",
            window,
            vm.SelectedBackdropMode,
            vm.ReducedTransparency,
            vm.ReducedMotion);
        // The theme file brings its own accent; put the saved one back before the dock and widgets are built.
        window.OnLiveAccentPreview(vm.SelectedAccentHex);

        MainWindow = window;

        if (!isCapture && _showEvent != null)
        {
            _listenCts = new CancellationTokenSource();
            var token = _listenCts.Token;
            var evt = _showEvent;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                while (!token.IsCancellationRequested)
                {
                    if (evt.WaitOne(500) && !token.IsCancellationRequested)
                    {
                        Dispatcher.BeginInvoke(new Action(() => window.RestoreFromTray()));
                    }
                }
            });
        }

        if (isCapture)
        {
            window.Show();
            window.RunDemoCaptureAsync(captureDir!);
        }
        else if (startInTray && (vm.FloatingDockEnabled || vm.WidgetsEnabled || vm.CustomStartMenuEnabled))
        {
            // Boot silently into system tray while keeping Floating Dock, Widgets, and Start Menu active.
            window.InitializeBackgroundShell(prewarmDelay: TimeSpan.FromSeconds(60));
        }
        else
        {
            vm.EnsureListsLoaded();
            window.Show();
        }
    }

    /// <summary>Writes the error to the log and brings the dock and widgets back.</summary>
    private void LogAndRestart(object error)
    {
        try
        {
            (_logger ?? new AuraDiagnosticsLogger(new WindowsFileSystem(), new AuraPaths())).Error("Crash", error?.ToString() ?? "Unknown error");
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            // A crash right after starting would repeat forever.
            if (!ShouldRestartAfterCrash(DateTime.Now - self.StartTime)) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                System.Reflection.Assembly.GetExecutingAssembly().Location, "--tray " + AfterCrashArgument) { UseShellExecute = false });
        }
        catch { return; }
        Environment.Exit(1); // skips the Windows error dialog, which would hold the single-instance lock
    }

    internal static bool ShouldRestartAfterCrash(TimeSpan uptime) => uptime > TimeSpan.FromSeconds(60);

    private static bool WaitForCrashedInstance(Mutex mutex)
    {
        try { return mutex.WaitOne(TimeSpan.FromSeconds(15)); }
        catch (AbandonedMutexException) { return true; }
    }

    private static void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        WindowsShellNotifier.RestoreNativeTaskbarIfHidden();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { SystemEvents.SessionEnding -= OnSessionEnding; } catch { }
        try { WindowsShellNotifier.RestoreNativeTaskbarIfHidden(); } catch { }
        try { _listenCts?.Cancel(); } catch { }
        try { _showEvent?.Dispose(); } catch { }
        try
        {
            if (_instanceMutex != null)
            {
                try { _instanceMutex.ReleaseMutex(); } catch { }
                _instanceMutex.Dispose();
            }
        }
        catch { }
        base.OnExit(e);
    }
}
