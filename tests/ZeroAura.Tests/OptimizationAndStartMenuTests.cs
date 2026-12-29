using System.IO;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.UI.Shared.Controls;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Tests;

public sealed class OptimizationAndStartMenuTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ZeroAura.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate ZeroAura.sln.");
    }

    [Fact]
    public void StartMenuAppCatalog_FiltersPrioritizesPrefix_AndIgnoresNoise()
    {
        var apps = new List<StartMenuAppEntry>
        {
            new() { Name = "My Calculator Helper", ShortcutPath = "a.lnk" },
            new() { Name = "Calculator", ShortcutPath = "b.lnk" },
            new() { Name = "Notepad", ShortcutPath = "c.lnk" }
        };

        Assert.Equal(3, StartMenuAppCatalog.FilterApps(apps, null).Count);
        Assert.Equal(3, StartMenuAppCatalog.FilterApps(apps, "   ").Count);

        var filtered = StartMenuAppCatalog.FilterApps(apps, "calc");
        Assert.Equal(2, filtered.Count);
        Assert.Equal("Calculator", filtered[0].Name);
        Assert.Equal("My Calculator Helper", filtered[1].Name);

        Assert.True(StartMenuAppCatalog.IsNoiseShortcut("Uninstall App"));
        Assert.True(StartMenuAppCatalog.IsNoiseShortcut("ReadMe"));
        Assert.True(StartMenuAppCatalog.IsNoiseShortcut("Online Documentation"));
        Assert.False(StartMenuAppCatalog.IsNoiseShortcut("Windows Terminal"));
        Assert.False(StartMenuAppCatalog.IsNoiseShortcut("HelpDesk"));
    }

    [Fact]
    public void AuraUserState_RoundTrip_PreservesCustomStartMenuEnabled()
    {
        var original = new AuraUserState { CustomStartMenuEnabled = true, ActiveCursorScheme = "W11ConceptDark" };
        var ser = new DataContractJsonSerializer(typeof(AuraUserState));
        using var ms = new MemoryStream();
        ser.WriteObject(ms, original);
        ms.Position = 0;
        var decoded = (AuraUserState)ser.ReadObject(ms)!;

        Assert.True(decoded.CustomStartMenuEnabled);
        Assert.Equal("W11ConceptDark", decoded.ActiveCursorScheme);
    }

    [Fact]
    public void MainWindowXaml_HasZeroDuplicateCoreControls()
    {
        string xamlPath = Path.Combine(FindRepoRoot(), "src", "ZeroAura.Personalization", "MainWindow.xaml");
        string xaml = File.ReadAllText(xamlPath);

        string[] uniqueBindings =
        {
            "IsChecked=\"{Binding WidgetsEnabled}\"",
            "IsChecked=\"{Binding FloatingDockEnabled}\"",
            "IsChecked=\"{Binding CustomStartMenuEnabled}\"",
            "IsChecked=\"{Binding LaunchAtStartup}\"",
            "IsChecked=\"{Binding KeepRunningInTray}\"",
            "IsChecked=\"{Binding AutoPauseInGames}\"",
            "Command=\"{Binding ApplySelectedThemeCommand}\"",
            "Command=\"{Binding RestoreLatestSnapshotCommand}\"",
            "Command=\"{Binding PreviewDryRunCommand}\""
        };

        foreach (string binding in uniqueBindings)
        {
            int count = Regex.Matches(xaml, Regex.Escape(binding)).Count;
            Assert.Equal(1, count);
        }
    }

    [Fact]
    public void FloatingDock_CachesRunningIcons_WithoutExtractingInsideEnumerationLoop()
    {
        string dockPath = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Controls", "AuraFloatingDockWindow.cs");
        string src = File.ReadAllText(dockPath);

        Assert.Contains("_runningIconCache", src, StringComparison.Ordinal);
        Assert.Contains("GetCachedRunningIcon", src, StringComparison.Ordinal);

        int enumStart = src.IndexOf("private List<RunningAppEntry> EnumerateGroupedRunningWindows()", StringComparison.Ordinal);
        Assert.True(enumStart > 0);
        int enumEnd = src.IndexOf("private static string GetNormalizedExeKey", enumStart, StringComparison.Ordinal);
        string enumBody = src.Substring(enumStart, enumEnd - enumStart);
        Assert.DoesNotContain("TryGetWindowIcon", enumBody, StringComparison.Ordinal);
    }

    [Fact]
    public void TrayHelper_UsesZeroPixelClipRegionAndClearsRegionOnRestore()
    {
        string root = FindRepoRoot();
        string helper = File.ReadAllText(Path.Combine(root, "src", "ZeroAura.UI.Shared", "Helpers", "NativeWindowsTrayHelper.cs"));
        string notifier = File.ReadAllText(Path.Combine(root, "src", "ZeroAura.ThemeEngine", "Platform", "WindowsShellNotifier.cs"));

        foreach (string src in new[] { helper, notifier })
        {
            Assert.Contains("CreateRectRgn(0, 0, 0, 0)", src, StringComparison.Ordinal);
            Assert.Contains("SetWindowRgn(", src, StringComparison.Ordinal);
            Assert.Contains("SetWindowRgn(primary, IntPtr.Zero, true)", src, StringComparison.Ordinal);
            Assert.Contains("SetWindowRgn(sec, IntPtr.Zero, true)", src, StringComparison.Ordinal);
        }

        Assert.Contains("SendWinBThenEnter()", helper, StringComparison.Ordinal);
        Assert.Contains("SendEscape()", helper, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowWindow(existingOv, SwShow)", helper, StringComparison.Ordinal);
    }

    [Fact]
    public void DesktopWallpaperTransition_UsesOpaqueChildWindowAndLiveResolver()
    {
        string path = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Controls", "DesktopWallpaperTransitionWindow.cs");
        string src = File.ReadAllText(path);

        Assert.Contains("CreateWindowExW", src, StringComparison.Ordinal);
        Assert.Contains("WsExLayered", src, StringComparison.Ordinal);
        Assert.Contains("SetLayeredWindowAttributes", src, StringComparison.Ordinal);
        Assert.Contains("CreateDIBSection", src, StringComparison.Ordinal);
        Assert.Contains("public static string? ResolveLiveWallpaperPath(", src, StringComparison.Ordinal);
        Assert.Contains("WsChild", src, StringComparison.Ordinal);
        // A top-level popup would cover the desktop icons.
        Assert.DoesNotContain("WsPopup", src, StringComparison.Ordinal);

        // Without supportedOS Windows refuses to create layered child windows.
        string appDir = Path.Combine(FindRepoRoot(), "src", "ZeroAura.Personalization");
        Assert.Contains("<ApplicationManifest>app.manifest</ApplicationManifest>", File.ReadAllText(Path.Combine(appDir, "ZeroAura.Personalization.csproj")), StringComparison.Ordinal);
        Assert.Contains("8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a", File.ReadAllText(Path.Combine(appDir, "app.manifest")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AuraWallpaperTransition.Grow)]
    [InlineData(AuraWallpaperTransition.Wipe)]
    [InlineData(AuraWallpaperTransition.Wave)]
    [InlineData(AuraWallpaperTransition.Center)]
    [InlineData(AuraWallpaperTransition.Outer)]
    [InlineData(AuraWallpaperTransition.Fade)]
    public void DesktopWallpaperTransition_RevealsFromAllOldToAllNewWithoutGoingBack(AuraWallpaperTransition transition)
    {
        const int w = 1920, h = 1080;
        var origin = new System.Windows.Point(0.3, 0.8);
        for (int y = 0; y < h; y += 83)
        {
            for (int x = 0; x < w; x += 101)
            {
                double last = DesktopWallpaperTransitionWindow.Coverage(transition, 0.0, x, y, w, h, origin);
                Assert.Equal(0.0, last);
                for (int step = 1; step <= 40; step++)
                {
                    double now = DesktopWallpaperTransitionWindow.Coverage(transition, step / 40.0, x, y, w, h, origin);
                    Assert.True(now >= last);
                    last = now;
                }
                Assert.Equal(1.0, last, 6);
            }
        }
    }

    [Fact]
    public void StartMenu_UsesNativeLiquidGlassGearIconAndInterruptibleSpring()
    {
        string path = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Controls", "AuraStartMenuWindow.cs");
        string src = File.ReadAllText(path);

        Assert.Contains("CaptureLiveGlassBackdrop", src, StringComparison.Ordinal);
        Assert.Contains("BlurEffect", src, StringComparison.Ordinal);
        Assert.Contains("SettingsGearPath", src, StringComparison.Ordinal);
        Assert.Contains("AuraSpringAnimator", src, StringComparison.Ordinal);
        Assert.Contains("DismissAnimated", src, StringComparison.Ordinal);
        Assert.Contains("BitmapCache", src, StringComparison.Ordinal);
        Assert.Contains("EvictIdleBitmaps", src, StringComparison.Ordinal);
        Assert.Contains("SetForegroundWindow", src, StringComparison.Ordinal);
        Assert.Contains("Keyboard.Focus(_searchBox)", src, StringComparison.Ordinal);
        Assert.Contains("HydrateResultIconsAsync", src, StringComparison.Ordinal);
        Assert.Contains("ScrollUnit.Pixel", src, StringComparison.Ordinal);
        Assert.Contains("HydrateVisibleResultIcons", src, StringComparison.Ordinal);
        Assert.Contains("int.MaxValue", src, StringComparison.Ordinal);
        Assert.DoesNotContain("new ScrollViewer", src, StringComparison.Ordinal);
        Assert.DoesNotContain("FindTagged<", src, StringComparison.Ordinal);
        Assert.DoesNotContain("Customize theme & widgets", src, StringComparison.Ordinal);
        Assert.DoesNotContain("Focus & schedule", src, StringComparison.Ordinal);

        string csprojSrc = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "ZeroAura.Personalization", "ZeroAura.Personalization.csproj"));
        Assert.Contains("<AssemblyTitle>ZERO AURA</AssemblyTitle>", csprojSrc, StringComparison.Ordinal);
        Assert.Contains("<Version>1.6.4</Version>", csprojSrc, StringComparison.Ordinal);

        string appCs = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "ZeroAura.Personalization", "App.xaml.cs"));
        Assert.Contains("vm.CustomStartMenuEnabled", appCs, StringComparison.Ordinal);

        string catalogSrc = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Helpers", "StartMenuAppCatalog.cs"));
        Assert.Contains("INotifyPropertyChanged", catalogSrc, StringComparison.Ordinal);
        Assert.Contains("NeedsAsyncIconLoad", catalogSrc, StringComparison.Ordinal);
        Assert.Contains("ResolveIconOnBackgroundThread", catalogSrc, StringComparison.Ordinal);

        string mainCs = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "ZeroAura.Personalization", "MainWindow.xaml.cs"));
        Assert.Contains("DispatcherPriority.Send", mainCs, StringComparison.Ordinal);

        string glassPath = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Helpers", "AuraGlassBackdrop.cs");
        string glassSrc = File.ReadAllText(glassPath);
        Assert.Contains("CaptureLiveGlassBackdrop", glassSrc, StringComparison.Ordinal);
        Assert.Contains("FormatConvertedBitmap", glassSrc, StringComparison.Ordinal);
        Assert.Contains("PixelFormats.Bgr32", glassSrc, StringComparison.Ordinal);

        string springPath = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Helpers", "AuraSpring.cs");
        string springSrc = File.ReadAllText(springPath);
        Assert.Contains("ActiveAnimators", springSrc, StringComparison.Ordinal);
        Assert.Contains("OnSharedRendering", springSrc, StringComparison.Ordinal);
        Assert.Contains("_framesSinceStart", springSrc, StringComparison.Ordinal);

        string dockPath = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Controls", "AuraFloatingDockWindow.cs");
        string dockSrc = File.ReadAllText(dockPath);
        int waveStart = dockSrc.IndexOf("private void ApplyWaveMagnification(", StringComparison.Ordinal);
        Assert.True(waveStart > 0);
        int waveEnd = dockSrc.IndexOf("private void ResetWaveMagnification()", waveStart, StringComparison.Ordinal);
        string waveBody = dockSrc.Substring(waveStart, waveEnd - waveStart);
        Assert.DoesNotContain(".ToList()", waveBody, StringComparison.Ordinal);
    }

    [Fact]
    public void WindowsKeyHook_IgnoresInjectedKeysAndPreservesCombos()
    {
        string path = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Helpers", "WindowsKeyHook.cs");
        string src = File.ReadAllText(path);

        Assert.Contains("LlkhfInjected", src, StringComparison.Ordinal);
        Assert.Contains("VkMaskUnassigned", src, StringComparison.Ordinal);
        Assert.Contains("_comboUsed = true;", src, StringComparison.Ordinal);
        Assert.Contains("UnhookWindowsHookEx", src, StringComparison.Ordinal);
    }

    [Fact]
    public void UserState_DefaultsLaunchAtStartupAndStartMenuCustomizations()
    {
        var ser = new DataContractJsonSerializer(typeof(AuraUserState));

        using (var legacyMs = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{}")))
        {
            var legacy = (AuraUserState)ser.ReadObject(legacyMs)!;
            Assert.Null(legacy.LaunchAtStartup);
            Assert.Null(legacy.StartMenuHookWinKey);
            Assert.Null(legacy.StartMenuLayout);
            Assert.Null(legacy.StartMenuOpacity);
            Assert.Null(legacy.StartMenuShowQuickFolders);
            Assert.Null(legacy.StartMenuShowAllApps);
        }

        var original = new AuraUserState
        {
            LaunchAtStartup = false,
            CustomStartMenuEnabled = true,
            StartMenuHookWinKey = true,
            StartMenuLayout = "Expanded",
            StartMenuOpacity = 0.78,
            StartMenuShowQuickFolders = false,
            StartMenuShowAllApps = true
        };
        using var ms = new MemoryStream();
        ser.WriteObject(ms, original);
        ms.Position = 0;
        var decoded = (AuraUserState)ser.ReadObject(ms)!;

        Assert.False(decoded.LaunchAtStartup);
        Assert.True(decoded.CustomStartMenuEnabled);
        Assert.True(decoded.StartMenuHookWinKey);
        Assert.Equal("Expanded", decoded.StartMenuLayout);
        Assert.Equal(0.78, decoded.StartMenuOpacity);
        Assert.False(decoded.StartMenuShowQuickFolders);
        Assert.True(decoded.StartMenuShowAllApps);
    }

    [Fact]
    public void WindowsKeyHook_SwallowsHardwareKeyUpAndInjectsAtomicMaskSequence()
    {
        string path = Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Helpers", "WindowsKeyHook.cs");
        string src = File.ReadAllText(path);

        Assert.Contains("SendMaskAndWinUp", src, StringComparison.Ordinal);
        Assert.Contains("return new IntPtr(1);", src, StringComparison.Ordinal);
        Assert.Contains("TriggerDebounceTicks", src, StringComparison.Ordinal);
    }

    [Fact]
    public void SafeSystemPower_RoutesModernStandbyAwayFromSetSuspendState()
    {
        Assert.True(SafeSystemPower.ShouldUseModernStandbySleep(aoAc: true, systemS3: true));
        Assert.True(SafeSystemPower.ShouldUseModernStandbySleep(aoAc: false, systemS3: false));
        Assert.False(SafeSystemPower.ShouldUseModernStandbySleep(aoAc: false, systemS3: true));
    }

    [Fact]
    public void StartMenuAppCatalog_EvaluatesMathAndRanksMultiSourceSearch()
    {
        Assert.True(StartMenuAppCatalog.TryEvaluateMath("24 * 7", out string r1));
        Assert.Equal("168", r1);
        Assert.True(StartMenuAppCatalog.TryEvaluateMath("(1920/16)*9", out string r2));
        Assert.Equal("1080", r2);
        Assert.False(StartMenuAppCatalog.TryEvaluateMath("notepad", out _));
        Assert.False(StartMenuAppCatalog.TryEvaluateMath("10/0", out _));

        var apps = new List<StartMenuAppEntry> { new() { Name = "Display Fusion", ShortcutPath = "df.lnk" } };
        var files = new List<RecentFileEntry> { new() { Name = "display-notes.txt", TargetPath = "dn.txt", TimeAgo = "5m ago" } };

        var allHits = StartMenuAppCatalog.SearchAll("display", "All", apps, files);
        Assert.True(allHits.Count >= 3);
        int appIdx = allHits.FindIndex(h => h.Kind == "App");
        int fileIdx = allHits.FindIndex(h => h.Kind == "File");
        int setIdx = allHits.FindIndex(h => h.Kind == "Setting");
        Assert.True(appIdx >= 0 && fileIdx > appIdx && setIdx > fileIdx, $"Expected App < File < Setting, got {appIdx}, {fileIdx}, {setIdx}");

        string catalogSrc = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "ZeroAura.UI.Shared", "Helpers", "StartMenuAppCatalog.cs"));
        Assert.Contains("shell:AppsFolder", catalogSrc, StringComparison.Ordinal);
        Assert.Contains("QueryWindowsSearchIndex", catalogSrc, StringComparison.Ordinal);

        var mathHits = StartMenuAppCatalog.SearchAll("12+30", "All", apps, files);
        Assert.Equal("Calculator", mathHits[0].Kind);
        Assert.Equal("42", mathHits[0].Title);

        // Verify uncapped category browse (int.MaxValue) never overflows List capacity.
        var uncappedApps = StartMenuAppCatalog.SearchAll("", "Apps", apps, files, files, maxResults: int.MaxValue);
        Assert.Single(uncappedApps);
    }

    [Fact]
    public void CursorOptions_KeepOnlyW11ConceptAndWindowsDefault()
    {
        string root = FindRepoRoot();
        string xaml = File.ReadAllText(Path.Combine(root, "src", "ZeroAura.Personalization", "MainWindow.xaml"));
        string cursorsJson = File.ReadAllText(Path.Combine(root, "assets", "cursors", "cursors.json"));

        Assert.DoesNotContain("ConverterParameter=AuraDark", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ConverterParameter=AuraLight", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("aura-dark", cursorsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("aura-light", cursorsJson, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(root, "assets", "cursors", "aura-dark")));
        Assert.False(Directory.Exists(Path.Combine(root, "assets", "cursors", "aura-light")));
    }

    [Fact]
    public void IconPackApplier_ThemesFoldersInBothZeroAuraAndMixedModes()
    {
        string path = Path.Combine(FindRepoRoot(), "src", "ZeroAura.ThemeEngine", "Appliers", "IconPackApplier.cs");
        string src = File.ReadAllText(path);

        Assert.Contains("FolderProgIdMap", src, StringComparison.Ordinal);
        Assert.Contains("FileProgIdMap", src, StringComparison.Ordinal);
        Assert.Contains("ApplyShellIconsHklmDirect", src, StringComparison.Ordinal);
        Assert.Contains("ClearOwnedShellIconsHklmDirect", src, StringComparison.Ordinal);
    }

    [Fact]
    public void ContextAndTrayMenus_UseFrostedWpfStylesInsteadOfWinFormsPopup()
    {
        string root = FindRepoRoot();
        string styles = File.ReadAllText(Path.Combine(root, "src", "ZeroAura.UI.Shared", "Themes", "AuraBaseStyles.xaml"));
        string tray = File.ReadAllText(Path.Combine(root, "src", "ZeroAura.Personalization", "Helpers", "AuraSystemTrayHost.cs"));

        Assert.Contains("TargetType=\"{x:Type ContextMenu}\"", styles, StringComparison.Ordinal);
        Assert.Contains("AuraTrayMenuWindow", tray, StringComparison.Ordinal);
        Assert.DoesNotContain("ContextMenuStrip", tray, StringComparison.Ordinal);
    }
}
