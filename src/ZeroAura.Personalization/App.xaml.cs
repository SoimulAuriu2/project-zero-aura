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

        if (!string.IsNullOrWhiteSpace(applyShellIconsDir))
        {
            ZeroAura.ThemeEngine.Appliers.IconPackApplier.ApplyShellIconsHklmDirect(applyShellIconsDir!);
            new WindowsShellNotifier().NotifyShellIconsChanged(rebuildCache: true, restartExplorer: true);
            Shutdown(0);
            return;
        }

        if (clearShellIcons)
        {
            ZeroAura.ThemeEngine.Appliers.IconPackApplier.ClearOwnedShellIconsHklmDirect();
            new WindowsShellNotifier().NotifyShellIconsChanged(rebuildCache: true, restartExplorer: true);
            Shutdown(0);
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
                WindowsShellNotifier.RestoreNativeTaskbarStatic();
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, _) =>
        {
            WindowsShellNotifier.RestoreNativeTaskbarStatic();
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            args.SetObserved();
        };
        SystemEvents.SessionEnding += OnSessionEnding;

        if (!isCapture)
        {
            bool createdNew;
            _instanceMutex = new Mutex(true, SingleInstanceMutexName, out createdNew);
            if (!createdNew)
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
        var logger = new AuraDiagnosticsLogger(fs, paths);
        var sync = new ProjectZeroSyncService(registry, fs, shell, paths);
        var manager = new ThemeTransactionManager(registry, fs, shell, paths, catalog, snapshots, logger);
        var presets = new PresetService(paths, assetsRoot);

        var vm = new PersonalizationViewModel(manager, catalog, sync, snapshots, logger, paths, presets);
        var window = new MainWindow(vm, isDemoCapture: isCapture);

        AuraThemeManager.ApplyTheme(
            Resources,
            vm.SelectedTheme?.Id ?? "aura-dark",
            window,
            vm.SelectedBackdropMode,
            vm.ReducedTransparency,
            vm.ReducedMotion);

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
            window.InitializeBackgroundShell();
        }
        else
        {
            window.Show();
        }
    }

    private static void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        WindowsShellNotifier.RestoreNativeTaskbarStatic();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { SystemEvents.SessionEnding -= OnSessionEnding; } catch { }
        try { WindowsShellNotifier.RestoreNativeTaskbarStatic(); } catch { }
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
