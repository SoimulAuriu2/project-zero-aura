using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;
using ZeroAura.Tests.Fakes;
using ZeroAura.UI.Shared.Controls;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Tests;

public sealed class WidgetsWallpapersUpdateTests
{
    private static readonly Rect Main = new(0, 0, 1920, 1080);
    private static readonly Rect Left = new(-1280, 200, 1280, 720);

    [Fact]
    public void KeepVisible_LeavesWidgetsOnAnyScreenAndRescuesTheRest()
    {
        var onSecond = new Rect(-900, 400, 200, 100);
        Assert.Equal(onSecond, ScreenAreas.KeepVisible(onSecond, new[] { Main, Left }));
        // Second monitor unplugged: comes to the main one.
        Assert.True(Main.Contains(ScreenAreas.KeepVisible(onSecond, new[] { Main })));
        // Above the shorter monitor is inside the combined desktop, but on no screen.
        Assert.True(Left.Contains(ScreenAreas.KeepVisible(new Rect(-900, 0, 200, 100), new[] { Main, Left })));
    }

    [Fact]
    public void WidgetSizeAndLock_SurviveSavingAndOldSettings()
    {
        var cfg = new AuraWidgetConfig { ShowClock = true };
        cfg.WidgetScales["DigitalClock"] = 1.5;
        cfg.WidgetScales["Weather"] = 99;
        cfg.LockedWidgets.Add("DigitalClock");
        var back = AuraJson.Deserialize<AuraWidgetConfig>(AuraJson.Serialize(cfg))!.Clone();
        Assert.Equal(1.5, back.GetScale("DigitalClock"));
        Assert.Equal(AuraWidgetConfig.MaxScale, back.GetScale("Weather"));
        Assert.Equal(new[] { "DigitalClock" }, back.LockedWidgets);

        var old = AuraJson.Deserialize<AuraWidgetConfig>("{}")!;
        Assert.Equal(1.0, old.GetScale("DigitalClock"));
        Assert.Empty(old.Clone().LockedWidgets);
    }

    [Fact]
    public void FitLayout_KeepsSecondMonitorWidgetsWhenTheScreenIsTheSame()
    {
        var cfg = new AuraWidgetConfig { ShowClock = true, ClockX = -900, ClockY = 400, LayoutWidth = 1920, LayoutHeight = 1080 };
        AuraDesktopWidgetWindow.FitLayoutToScreen(cfg, 1920, 1080);
        Assert.Equal((-900.0, 400.0), (cfg.ClockX, cfg.ClockY));
    }

    [Fact]
    public void LocalWallpapers_ImportOnceKeepBothNamesAndRemoveOnlyTheirOwn()
    {
        using var fs = new IsolatedTestFileSystem();
        Directory.CreateDirectory(fs.DataRoot);
        string a = MakePng(Path.Combine(fs.DataRoot, "a", "sea.png"), 10), b = MakePng(Path.Combine(fs.DataRoot, "b", "sea.png"), 200);
        var store = new LocalWallpaperStore(Path.Combine(fs.DataRoot, "Mine"));
        Assert.Empty(store.List());
        string first = store.Import(a);
        Assert.Equal(first, store.Import(a));
        Assert.NotEqual(first, store.Import(b));
        Assert.Equal(2, store.List().Count);

        string fake = Path.Combine(fs.DataRoot, "fake.png");
        File.WriteAllText(fake, "not an image");
        Assert.ThrowsAny<Exception>(() => store.Import(fake));
        Assert.Throws<InvalidOperationException>(() => store.Remove(a));
        store.Remove(first);
        Assert.True(File.Exists(a));
        Assert.Single(store.List());
    }

    [Fact]
    public void SharedWallpaperCopy_CarriesNoMetadata()
    {
        using var fs = new IsolatedTestFileSystem();
        Directory.CreateDirectory(fs.DataRoot);
        string photo = Path.Combine(fs.DataRoot, "photo.jpg"), clean = Path.Combine(fs.DataRoot, "clean.jpg");
        var meta = new BitmapMetadata("jpg") { CameraModel = "SecretCam" };
        var enc = new JpegBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(800, 400, 96, 96, PixelFormats.Bgr24, null, new byte[800 * 3 * 400], 800 * 3), null, meta, null));
        using (var o = File.Create(photo)) enc.Save(o);
        Assert.Contains("SecretCam", File.ReadAllText(photo, System.Text.Encoding.ASCII));

        LocalWallpaperStore.SaveCleanJpeg(photo, clean, 640);
        Assert.DoesNotContain("SecretCam", File.ReadAllText(clean, System.Text.Encoding.ASCII));
        using var input = File.OpenRead(clean);
        Assert.Equal(640, BitmapFrame.Create(input).PixelWidth);
    }

    [Theory]
    [InlineData("v1.6", "1.6.0")]
    [InlineData("1.6.0.0", "1.6.0")]
    [InlineData("v1.10.2", "1.10.2")]
    [InlineData("nightly", "0.0.0")]
    [InlineData(null, "0.0.0")]
    public void UpdateVersions_AreComparable(string? tag, string expected) => Assert.Equal(Version.Parse(expected), AppUpdater.ParseVersion(tag));

    [Fact]
    public void UpdateHash_MustMatchTheRightFile()
    {
        using var fs = new IsolatedTestFileSystem();
        Directory.CreateDirectory(fs.DataRoot);
        string file = Path.Combine(fs.DataRoot, "ZeroAura-win-x64.zip");
        File.WriteAllText(file, "payload");
        string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant();
        Assert.True(AppUpdater.HashMatches(file, hash + "  ZeroAura-win-x64.zip\n"));
        Assert.False(AppUpdater.HashMatches(file, hash + "  other.zip\n"));
        Assert.False(AppUpdater.HashMatches(file, new string('0', 64) + "  ZeroAura-win-x64.zip\n"));
        Assert.False(AppUpdater.HashMatches(file, string.Empty));
    }

    [Fact]
    public void UpdateReplace_CopiesAllOrPutsEverythingBack()
    {
        using var fs = new IsolatedTestFileSystem();
        Directory.CreateDirectory(fs.DataRoot);
        string src = Path.Combine(fs.DataRoot, "new"), dst = Path.Combine(fs.DataRoot, "app"), old = Path.Combine(fs.DataRoot, "old");
        void Put(string dir, string name, string text)
        {
            string p = Path.Combine(dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, text);
        }
        Put(dst, AppUpdater.ExeName, "v1"); Put(dst, "z.dll", "v1"); Put(dst, "user.txt", "keep");
        Put(src, AppUpdater.ExeName, "v2"); Put(src, "z.dll", "v2"); Put(src, @"assets\n.txt", "v2");

        using (File.Open(Path.Combine(dst, "z.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<IOException>(() => AppUpdater.ReplaceFiles(src, dst, old));
        }
        Assert.Equal("v1", File.ReadAllText(Path.Combine(dst, AppUpdater.ExeName)));
        Assert.Equal("v1", File.ReadAllText(Path.Combine(dst, "z.dll")));

        AppUpdater.ReplaceFiles(src, dst, old);
        Assert.Equal("v2", File.ReadAllText(Path.Combine(dst, AppUpdater.ExeName)));
        Assert.Equal("v2", File.ReadAllText(Path.Combine(dst, "assets", "n.txt")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(dst, "user.txt")));
    }

    private static string MakePng(string path, byte shade)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(8, 8, 96, 96, PixelFormats.Gray8, null, Enumerable.Repeat(shade, 64).ToArray(), 8)));
        using var o = File.Create(path);
        enc.Save(o);
        return path;
    }
}
