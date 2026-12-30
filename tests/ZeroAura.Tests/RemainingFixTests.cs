using Microsoft.Win32;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Services;
using ZeroAura.Tests.Fakes;
using ZeroAura.UI.Shared.Controls;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Tests;

public sealed class RemainingFixTests : IDisposable
{
    private readonly IsolatedTestFileSystem _fs = new();

    public void Dispose() => _fs.Dispose();

    [Fact]
    public void Log_KeepsOldLines_AndTrimsWhenTooLarge()
    {
        var paths = new AuraPaths(_fs.DataRoot, _fs.SharedLockScreenDir, _fs.ProjectZeroInstallDir, _fs.ProjectZeroIconsDir);
        var log = new AuraDiagnosticsLogger(_fs, paths);
        log.Info("a", "first");
        log.Info("a", "second");
        Assert.Contains("first", File.ReadAllText(log.LogFilePath));

        File.WriteAllText(log.LogFilePath, new string('x', 3 * 1024 * 1024));
        var next = new AuraDiagnosticsLogger(_fs, paths);
        next.Info("a", "after");
        Assert.True(new FileInfo(log.LogFilePath).Length < 2 * 1024 * 1024);
        Assert.Contains("after", File.ReadAllText(log.LogFilePath));
    }

    private (string Source, string Target) Install(string name)
    {
        string root = Path.Combine(_fs.TempRoot, name), source = Path.Combine(root, "new"), target = Path.Combine(root, "app");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(target);
        foreach (string file in new[] { "a.dll", "b.dll", "ZeroAuraPersonalization.exe" })
        {
            File.WriteAllText(Path.Combine(source, file), "new");
            File.WriteAllText(Path.Combine(target, file), "old");
        }
        return (source, target);
    }

    [Fact]
    public void Update_ThatFailsHalfway_PutsTheOldFilesBack()
    {
        var (source, target) = Install("update");
        using (new FileStream(Path.Combine(target, "b.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => AppUpdater.ReplaceFiles(source, target, Path.Combine(_fs.TempRoot, "backup")));
        }
        Assert.Equal("old", File.ReadAllText(Path.Combine(target, "a.dll")));
    }

    [Fact]
    public void Update_RejectsAWrongChecksum()
    {
        string file = Path.Combine(_fs.TempRoot, "app.zip");
        File.WriteAllText(file, "abc");
        const string right = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

        Assert.True(AppUpdater.HashMatches(file, right + "  app.zip\n"));
        Assert.False(AppUpdater.HashMatches(file, new string('0', 64) + "  app.zip\n"));
        Assert.False(AppUpdater.HashMatches(file, right + "  other.zip\n"));
    }

    [Fact]
    public void ShellIcons_PutBackTheOnesSomeoneElseHadSet()
    {
        const string shellIcons = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";
        string name = @"Software\ZeroAuraTest-" + Guid.NewGuid().ToString("N");
        string icons = Path.Combine(_fs.TempRoot, "ZeroAura", "Installed", "Icons"); // the path that marks an icon as ours
        Directory.CreateDirectory(icons);
        File.WriteAllText(Path.Combine(icons, "folder.ico"), "i");
        try
        {
            using var root = Registry.CurrentUser.CreateSubKey(name);
            using var key = root.CreateSubKey(shellIcons);
            key.SetValue("3", @"C:\mine.ico,0");

            IconPackApplier.ApplyShellIconsHklmDirect(icons, root);
            Assert.Contains("folder.ico", (string)key.GetValue("3")!);
            IconPackApplier.ClearOwnedShellIconsHklmDirect(root);

            Assert.Equal(@"C:\mine.ico,0", key.GetValue("3"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(name, throwOnMissingSubKey: false); }
    }

    [Fact]
    public void EmptyTimeline_KeepsTheLastOneForTheSameTrack()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        TimeSpan S(int s) => TimeSpan.FromSeconds(s);
        WindowsMediaSessionReader.KeepTimeline("song", S(60), S(240), playing: true, now);

        Assert.Equal((S(65), S(240)), WindowsMediaSessionReader.KeepTimeline("song", S(0), S(0), false, now.AddSeconds(5)));
        Assert.Equal((S(65), S(240)), WindowsMediaSessionReader.KeepTimeline("song", S(0), S(0), false, now.AddSeconds(50)));
        Assert.Equal((S(0), S(0)), WindowsMediaSessionReader.KeepTimeline("another", S(0), S(0), true, now.AddSeconds(51)));
    }

    [Fact]
    public void ElevationCheck_TellsProtectedProcessesFromOurOwn()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        Assert.True(AuraFloatingDockWindow.IsElevatedProcess(4)); // the Windows kernel
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        bool admin = new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        Assert.Equal(admin, AuraFloatingDockWindow.IsElevatedProcess((uint)self.Id));
    }
}
