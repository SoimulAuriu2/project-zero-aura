using System.IO;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Tests;

public sealed class NativeTrayAndMediaTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ZeroAura.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate ZeroAura.sln from test base directory.");
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(-15, "0:00")]
    [InlineData(5, "0:05")]
    [InlineData(65, "1:05")]
    [InlineData(248, "4:08")]
    [InlineData(3661, "1:01:01")]
    public void FormatMediaTime_FormatsDurationsCleanly(int seconds, string expected)
    {
        Assert.Equal(expected, WindowsMediaSessionReader.FormatMediaTime(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void FormatSourceAppName_HandlesAdditionalEdgeCases()
    {
        Assert.Equal("BRAVE", WindowsMediaSessionReader.FormatSourceAppName("BraveSoftware.Brave-Browser"));
        Assert.Equal("TIDAL", WindowsMediaSessionReader.FormatSourceAppName("WiMP.TidalDesktop!App"));
        Assert.Equal("MEDIA PLAYER", WindowsMediaSessionReader.FormatSourceAppName("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic"));
        Assert.Equal("NOW PLAYING", WindowsMediaSessionReader.FormatSourceAppName("   "));
    }

    [Fact]
    public async Task GetCurrentSessionAsync_CompletesWithoutThrowing()
    {
        var snap = await WindowsMediaSessionReader.GetCurrentSessionAsync();
        Assert.NotNull(snap);
        Assert.NotNull(snap.Title);
        Assert.NotNull(snap.Artist);
        Assert.NotNull(snap.SourceApp);
    }

    [Fact]
    public void FloatingDock_UsesNativeWindowsTray_WithoutProcessScrapingOrMouseHook()
    {
        string dockPath = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Controls", "AuraFloatingDockWindow.cs");
        string src = File.ReadAllText(dockPath);

        Assert.DoesNotContain("EnumerateBackgroundTrayApps", src, StringComparison.Ordinal);
        Assert.DoesNotContain("SetWindowsHookExW", src, StringComparison.Ordinal);
        Assert.DoesNotContain("WhMouseLl", src, StringComparison.Ordinal);
        Assert.Contains("NativeWindowsTrayHelper.ToggleOverflowAsync", src, StringComparison.Ordinal);
        Assert.Contains("NativeWindowsTrayHelper.RestoreNativeTaskbar", src, StringComparison.Ordinal);
    }

    [Fact]
    public void App_HooksCrashAndSessionTaskbarRestoration()
    {
        string appPath = Path.Combine(FindRepoRoot(), "src", "ZeroAura.Personalization", "App.xaml.cs");
        string src = File.ReadAllText(appPath);

        Assert.Contains("UnhandledException", src, StringComparison.Ordinal);
        Assert.Contains("DispatcherUnhandledException", src, StringComparison.Ordinal);
        Assert.Contains("SessionEnding", src, StringComparison.Ordinal);
        Assert.Contains("RestoreNativeTaskbarStatic", src, StringComparison.Ordinal);
        Assert.Contains("--restore-taskbar", src, StringComparison.Ordinal);
    }

    [Fact]
    public void NativeTrayHelper_UsesZeroFlashFastPath_AndRestoresLayeredStyleOnColdStart()
    {
        string path = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Helpers", "NativeWindowsTrayHelper.cs");
        string src = File.ReadAllText(path);

        Assert.Contains("WsExLayered", src, StringComparison.Ordinal);
        Assert.Contains("SetLayeredWindowAttributes", src, StringComparison.Ordinal);
        Assert.Contains("SetWindowLongPtr64(shellTray, GwlExStyle, origEx)", src, StringComparison.Ordinal);
        int fastPathIdx = src.IndexOf("if (existingOv != IntPtr.Zero)", StringComparison.Ordinal);
        int coldStartIdx = src.IndexOf("IntPtr shellTray = FindWindowW", StringComparison.Ordinal);
        Assert.True(fastPathIdx > 0 && coldStartIdx > fastPathIdx);
    }

    [Fact]
    public void FloatingDock_AnimatesTrayChevron_AndGuardsNativeTaskbarOnWinEvent()
    {
        string path = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Controls", "AuraFloatingDockWindow.cs");
        string src = File.ReadAllText(path);

        Assert.Contains("_trayChevronRotate", src, StringComparison.Ordinal);
        Assert.Contains("180.0", src, StringComparison.Ordinal);
        Assert.Contains("_trayWasOpenOnMouseDown", src, StringComparison.Ordinal);
        Assert.Contains("EventObjectShow", src, StringComparison.Ordinal);
        Assert.Contains("SetTrayChevronState", src, StringComparison.Ordinal);
    }

    [Fact]
    public void StartMenu_RebuildsItemStyleOnThemeChange_AndGuardsDeactivateToggleRace()
    {
        string path = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Controls", "AuraStartMenuWindow.cs");
        string src = File.ReadAllText(path);

        Assert.Contains("_lastDeactivatedUtc", src, StringComparison.Ordinal);
        Assert.Contains("_appsList.ItemContainerStyle = BuildListItemStyle();", src, StringComparison.Ordinal);
        Assert.Contains("_hoverBrush", src, StringComparison.Ordinal);
    }
}
