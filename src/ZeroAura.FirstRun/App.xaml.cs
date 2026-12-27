using System.Windows;
using ZeroAura.FirstRun.Helpers;
using ZeroAura.FirstRun.ViewModels;
using ZeroAura.ThemeEngine.Platform;
using ZeroAura.ThemeEngine.Services;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.FirstRun;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool previewMode = false;
        string? captureDir = null;
        for (int i = 0; i < e.Args.Length; i++)
        {
            if (string.Equals(e.Args[i], "--preview", StringComparison.OrdinalIgnoreCase))
            {
                previewMode = true;
            }
            else if (string.Equals(e.Args[i], "--capture-demo", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                captureDir = e.Args[i + 1];
                previewMode = true;
            }
        }

        string assetsRoot = WizardAssets.FindAssetsRoot();
        var paths = new AuraPaths();
        var registry = new WindowsRegistryStore();
        var fs = new WindowsFileSystem();
        var shell = new WindowsShellNotifier();
        var catalog = new ThemeCatalogService(fs, assetsRoot, paths);
        var snapshots = new SnapshotRepository(fs, paths);
        var logger = new AuraDiagnosticsLogger(fs, paths);
        var sync = new ProjectZeroSyncService(registry, fs, shell, paths);
        var manager = new ThemeTransactionManager(registry, fs, shell, paths, catalog, snapshots, logger);

        var vm = new FirstRunViewModel(manager, catalog, sync, previewMode);
        var window = new MainWindow(vm);
        AuraThemeManager.ApplyTheme(Resources, vm.SelectedTheme?.Id ?? "aura-dark", window);
        MainWindow = window;
        window.Show();

        if (!string.IsNullOrWhiteSpace(captureDir))
        {
            window.RunDemoCaptureAsync(captureDir!);
        }
    }
}
