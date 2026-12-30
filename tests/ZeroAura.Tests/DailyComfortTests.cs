using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using ZeroAura.Core.Design;
using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;
using ZeroAura.UI.Shared.Controls;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Tests;

public sealed class DailyComfortTests
{
    private static T Read<T>(string json) =>
        (T)new DataContractJsonSerializer(typeof(T)).ReadObject(new MemoryStream(Encoding.UTF8.GetBytes(json)))!;

    private static string Write<T>(T value)
    {
        using var ms = new MemoryStream();
        new DataContractJsonSerializer(typeof(T)).WriteObject(ms, value);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static AuraFloatingDockWindow.PixelRect Rect(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };

    [Fact]
    public void Dock_GivesWay_OnlyToWindowsReachingIntoIt()
    {
        var dock = Rect(600, 980, 1320, 1060);
        Assert.True(AuraFloatingDockWindow.Covers(Rect(-8, -8, 1928, 1088), dock)); // maximized
        Assert.True(AuraFloatingDockWindow.Covers(Rect(1000, 200, 1800, 1010), dock));
        Assert.False(AuraFloatingDockWindow.Covers(Rect(100, 100, 900, 700), dock)); // well above it
        Assert.False(AuraFloatingDockWindow.Covers(Rect(1312, 200, 1900, 1080), dock)); // only the invisible border
        Assert.False(AuraFloatingDockWindow.Covers(Rect(1912, 0, 3848, 1088), dock)); // maximized on the next monitor
    }

    [Fact]
    public void DockPreview_KeepsTheWindowShape_AndStaysOnTheScreen()
    {
        var box = new AuraFloatingDockWindow.PixelRect { Left = 0, Top = 0, Right = 200, Bottom = 100 };
        var tall = AuraFloatingDockWindow.FitThumbnail(500, 1000, box);
        Assert.Equal((75, 0, 125, 100), (tall.Left, tall.Top, tall.Right, tall.Bottom));
        var icon = new AuraFloatingDockWindow.PixelRect { Left = 1900, Top = 1000, Right = 1920, Bottom = 1060 };
        Assert.Equal((1920 - 400 - 8, 1000 - 200 - 8), AuraFloatingDockWindow.PlacePreview(icon, 400, 200, 0, 1920, 8));
    }

    [Fact]
    public void Dock_OpenAppsKeepTheirPlace_WhenWindowsChangeOrder()
    {
        var order = new System.Collections.Generic.List<string>();
        AuraFloatingDockWindow.KeepOrder(order, new[] { "taskmgr", "unreal" });
        AuraFloatingDockWindow.KeepOrder(order, new[] { "unreal", "edge", "taskmgr" });
        Assert.Equal(new[] { "taskmgr", "unreal", "edge" }, order);
        AuraFloatingDockWindow.KeepOrder(order, new[] { "edge", "unreal" });
        Assert.Equal(new[] { "unreal", "edge" }, order);
    }

    [Fact]
    public void SeekBar_StaysWhereDropped_UntilThePlayerCatchesUp()
    {
        static TimeSpan S(double s) => TimeSpan.FromSeconds(s);
        Assert.Equal(S(60), AuraStartMenuWindow.ShownPosition(S(10), S(60), S(1), playing: false));
        Assert.Equal(S(61), AuraStartMenuWindow.ShownPosition(S(10), S(60), S(1), playing: true));
        Assert.Equal(S(61.5), AuraStartMenuWindow.ShownPosition(S(61.5), S(60), S(1), playing: true));
        Assert.Equal(S(10), AuraStartMenuWindow.ShownPosition(S(10), S(60), S(6), playing: true));
        Assert.Equal(S(10), AuraStartMenuWindow.ShownPosition(S(10), null, S(1), playing: true));
    }

    [Fact]
    public void Dock_WaitsForAMenu_OnlyWhereThereIsOne()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var menu = new System.Windows.Controls.ContextMenu();
                var child = new System.Windows.Controls.Border();
                var withMenu = new System.Windows.Controls.Border { ContextMenu = menu, Child = child };
                Assert.Same(menu, AuraFloatingDockWindow.MenuAt(child));
                Assert.Same(menu, AuraFloatingDockWindow.MenuAt(withMenu));
                Assert.Null(AuraFloatingDockWindow.MenuAt(new System.Windows.Controls.Border()));
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void StartMenuTint_IsNothingOverDark_AndEnoughOverLight()
    {
        var tint = new AuraRgb(255, 0x0A, 0x10, 0x1C);
        var ink = new AuraRgb(255, 0xF2, 0xF4, 0xF8);
        Assert.Equal(0.0, ContrastMath.TintForContrast(new AuraRgb(255, 20, 26, 38), tint, ink, 4.5));

        double sky = ContrastMath.TintForContrast(new AuraRgb(255, 150, 220, 230), tint, ink, 4.5);
        double white = ContrastMath.TintForContrast(new AuraRgb(255, 255, 255, 255), tint, ink, 4.5);
        Assert.InRange(sky, 0.2, white);
        Assert.InRange(white, sky, 0.7); // still see-through
        // The glass already over the wallpaper counts.
        Assert.True(ContrastMath.TintForContrast(new AuraRgb(255, 150, 220, 230), tint, ink, 4.5, new AuraRgb(120, 0x0A, 0x10, 0x1C)) < sky);
    }

    [Fact]
    public void WidgetText_SwitchesOnlyWhereTheWallpaperHidesIt()
    {
        var light = new AuraRgb(255, 0xF5, 0xF7, 0xFB);
        var dark = new AuraRgb(255, 0x1B, 0x1D, 0x22);
        var noGlass = new AuraRgb(0, 0, 0, 0);
        AuraRgb[] Wall(byte r, byte g, byte b) => Enumerable.Repeat(new AuraRgb(255, r, g, b), 24).ToArray();

        Assert.True(ContrastMath.OtherInkReadsBetter(Wall(150, 225, 230), noGlass, light, dark)); // bright sky
        Assert.False(ContrastMath.OtherInkReadsBetter(Wall(20, 40, 60), noGlass, light, dark)); // night
        Assert.True(ContrastMath.OtherInkReadsBetter(Wall(20, 40, 60), noGlass, dark, light));
        Assert.False(ContrastMath.OtherInkReadsBetter(Wall(70, 130, 135), noGlass, light, dark)); // a close call stays light
        // The normal dark card keeps its light text even over white.
        Assert.False(ContrastMath.OtherInkReadsBetter(Wall(255, 255, 255), new AuraRgb(133, 0x16, 0x1A, 0x24), light, dark));

        var grey = ContrastMath.StandOut(new AuraRgb(255, 0xB5, 0xBD, 0xC9), dark, new AuraRgb(255, 150, 225, 230), 3.0);
        Assert.True(ContrastMath.RelativeLuminance(grey) < 0.25);
        Assert.True(grey.B - grey.R > 20); // still a color, not plain grey
        var fine = ContrastMath.StandOut(light, light, new AuraRgb(255, 20, 26, 38), 3.0);
        Assert.Equal((light.R, light.G, light.B), (fine.R, fine.G, fine.B));
    }

    [Fact]
    public void WallpaperBehind_FindsTheRightSpot_WhenThePictureIsCropped()
    {
        // 4x1 picture on a 2:1 screen: only its middle half is visible. Blue left, red right.
        byte[] px = { 255, 0, 0, 0, 255, 0, 0, 0, 0, 0, 255, 0, 0, 0, 255, 0 };
        var screen = new System.Windows.Rect(100, 0, 200, 100);
        var left = ZeroAura.UI.Shared.Helpers.WallpaperBehind.Pick(px, 4, 1, screen, new System.Windows.Rect(110, 10, 50, 50));
        var right = ZeroAura.UI.Shared.Helpers.WallpaperBehind.Pick(px, 4, 1, screen, new System.Windows.Rect(240, 10, 50, 50));
        Assert.All(left, c => Assert.Equal((0, 255), ((int)c.R, (int)c.B)));
        Assert.All(right, c => Assert.Equal((255, 0), ((int)c.R, (int)c.B)));
    }

    [Fact]
    public void LastPageAndDockSetting_SurviveSaving_AndOldFilesStillLoad()
    {
        var back = Read<AuraUserState>(Write(new AuraUserState { LastPage = 4, DockHideWhenCovered = false }));
        Assert.Equal(4, back.LastPage);
        Assert.False(back.DockHideWhenCovered);

        var old = Read<AuraUserState>("{}");
        Assert.Equal(0, old.LastPage);
        Assert.Null(old.DockHideWhenCovered);
    }

    [Fact]
    public void NewWidgets_AreSaved_AndOldFilesGetAPlaceForThem()
    {
        var saved = Read<AuraWidgetConfig>(Write(new AuraWidgetConfig { ShowStorage = true, StorageX = 5, ShowNetwork = true, NetworkY = 6, ShowProgress = true, ProgressX = 7 })).Clone();
        Assert.True(saved.ShowStorage && saved.ShowNetwork && saved.ShowProgress);
        Assert.Equal((5, 6, 7), (saved.StorageX, saved.NetworkY, saved.ProgressX));

        var old = Read<AuraWidgetConfig>("{\"enabled\":true,\"showWeather\":true,\"weatherX\":10}");
        Assert.False(old.ShowStorage || old.ShowNetwork || old.ShowProgress);
        var fresh = new AuraWidgetConfig();
        foreach (var kind in new[] { AuraDesktopWidgetWindow.WidgetKind.Storage, AuraDesktopWidgetWindow.WidgetKind.Network, AuraDesktopWidgetWindow.WidgetKind.Progress })
        {
            Assert.Equal(AuraDesktopWidgetWindow.GetPosition(fresh, kind), AuraDesktopWidgetWindow.GetPosition(old, kind));
        }
    }

    [Fact]
    public void DailyWidgets_AreSaved_AndOffInOldFiles()
    {
        var cfg = new AuraWidgetConfig();
        cfg.SetShown("Tasks", true);
        cfg.SetPlace("Tasks", 5, 6);
        var saved = Read<AuraWidgetConfig>(Write(cfg)).Clone();
        Assert.True(saved.IsShown("Tasks"));
        Assert.Equal((5, 6), AuraDesktopWidgetWindow.GetPosition(saved, AuraDesktopWidgetWindow.WidgetKind.Tasks));
        saved.SetPlace("Tasks", 9, 9);
        Assert.Equal((5, 6), cfg.GetPlace("Tasks"));

        var old = Read<AuraWidgetConfig>("{\"enabled\":true}");
        foreach (string kind in AuraWidgetConfig.MoreKinds.Keys)
        {
            Assert.False(old.IsShown(kind));
            Assert.Equal(AuraWidgetConfig.MoreKinds[kind], old.GetPlace(kind));
            Assert.True(Enum.IsDefined(typeof(AuraDesktopWidgetWindow.WidgetKind), kind));
        }
    }

    [Fact]
    public void Widgets_NeverStayOnTopOfEachOther()
    {
        var screens = new[] { new System.Windows.Rect(0, 0, 1536, 864) };
        // Storage was dropped on the calendar.
        var cfg = new AuraWidgetConfig { ShowClock = false, ShowSystemStats = false, ShowCalendar = true, CalendarX = 912, CalendarY = 37, ShowStorage = true, StorageX = 1063, StorageY = 43 };
        Assert.True(AuraDesktopWidgetWindow.SeparateFaces(cfg, k => k == AuraDesktopWidgetWindow.WidgetKind.Storage, screens));
        Assert.Equal((912, 37), (cfg.CalendarX, cfg.CalendarY));
        var faces = AuraDesktopWidgetWindow.ShownFaces(cfg).Select(f => f.Face).ToList();
        Assert.False(faces[0].IntersectsWith(faces[1]));
        Assert.All(faces, f => Assert.True(screens[0].Contains(f)));
        Assert.False(AuraDesktopWidgetWindow.SeparateFaces(cfg, _ => false, screens)); // settled: nothing moves again

        cfg.StorageX = 1000;
        cfg.LockedWidgets = new List<string> { "Calendar", "Storage" };
        Assert.False(AuraDesktopWidgetWindow.SeparateFaces(cfg, _ => true, screens));
    }

    [Fact]
    public void DailyMath_GetsDatesAndSkyRight()
    {
        var utc = new DateTime(2026, 1, 15, 20, 5, 0, DateTimeKind.Utc);
        var city = DailyMath.DescribeCity(utc, TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time"), TimeZoneInfo.Utc);
        Assert.Equal(("05:05", "+9 h, tomorrow", false), city);
        foreach (var (_, zone) in DailyMath.Cities) Assert.NotNull(TimeZoneInfo.FindSystemTimeZoneById(zone));

        var newYear = DailyMath.DescribeCountdown(new DateTime(2026, 12, 31), null, null, null);
        Assert.Equal(("New Year 2027", "1", "day to go"), (newYear.Name, newYear.Number, newYear.Unit));
        var trip = DailyMath.DescribeCountdown(new DateTime(2026, 5, 6), "Trip", "2026-05-06", "2026-05-01");
        Assert.Equal(("Today", 1.0), (trip.Number, trip.Share));
        Assert.Equal("days ago", DailyMath.DescribeCountdown(new DateTime(2026, 5, 9), "Trip", "2026-05-06", "2026-05-01").Unit);

        var days = new List<string> { "2026-03-01", "2026-02-28", "2026-02-26" };
        Assert.Equal(2, DailyMath.Streak(days, new DateTime(2026, 3, 1)));
        Assert.Equal(2, DailyMath.Streak(days, new DateTime(2026, 3, 2))); // not ticked yet today
        Assert.Equal(0, DailyMath.Streak(days, new DateTime(2026, 3, 3)));

        var oslo = DailyMath.SunTimes(new DateTime(2026, 6, 21), 59.91, 10.75, out _)!.Value; // published: 01:54 and 20:44 UTC
        Assert.InRange(oslo.Rise, new DateTime(2026, 6, 21, 1, 49, 0), new DateTime(2026, 6, 21, 1, 59, 0));
        Assert.InRange(oslo.Set, new DateTime(2026, 6, 21, 20, 39, 0), new DateTime(2026, 6, 21, 20, 49, 0));
        Assert.Null(DailyMath.SunTimes(new DateTime(2026, 6, 21), 78, 15, out bool up));
        Assert.True(up);
        Assert.Null(DailyMath.SunTimes(new DateTime(2026, 12, 21), 78, 15, out up));
        Assert.False(up);

        Assert.InRange(DailyMath.MoonPhase(new DateTime(2026, 1, 3, 10, 3, 0, DateTimeKind.Utc)), 0.47, 0.53);
        Assert.Equal("New moon", DailyMath.MoonName(DailyMath.MoonPhase(new DateTime(2026, 8, 12, 17, 37, 0, DateTimeKind.Utc))));

        Assert.Equal((0, 4), DailyMath.BreathAt(0));
        Assert.Equal((2, 1), DailyMath.BreathAt(13));
        Assert.Null(DailyMath.BreathAt(56));
    }

    [Fact]
    public void WidgetNumbers_ReadWell()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            Assert.Equal("0 KB/s", AuraDesktopWidgetWindow.FormatSpeed(300));
            Assert.Equal("1.5 KB/s", AuraDesktopWidgetWindow.FormatSpeed(1536));
            Assert.Equal("1.0 MB/s", AuraDesktopWidgetWindow.FormatSpeed(1000 * 1024));
            Assert.Equal("250 GB", AuraDesktopWidgetWindow.FormatBytes(250.0 * 1024 * 1024 * 1024));

            var p = AuraDesktopWidgetWindow.DescribeProgress(new DateTime(2024, 12, 31, 12, 0, 0));
            Assert.Equal(new[] { "50%", "98%", "99%" }, p.Select(x => x.Value));
            Assert.All(p, x => Assert.InRange(x.Share, 0.0, 1.0));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Theory]
    [InlineData(60)]
    [InlineData(144)]
    [InlineData(240)]
    public void StartMenu_ArrivesQuickly_WithoutBouncing(int hz)
    {
        var s = new SpringState(0.0, AuraStartMenuWindow.OpenKick);
        double peak = 0.0, arrived = 0.0;
        for (int i = 1; i <= hz; i++)
        {
            s = AuraSpringMath.Step(s, 1.0, 1.0 / hz, AuraStartMenuWindow.OpenDamping, AuraStartMenuWindow.OpenResponse);
            peak = Math.Max(peak, s.Value);
            if (arrived == 0.0 && s.Value >= 0.996) arrived = (double)i / hz;
        }
        Assert.InRange(arrived, 0.1, 0.3);
        Assert.InRange(peak, 0.996, 1.01);
    }

    [Fact]
    public void SoftBlur_SpreadsLight_AndKeepsFlatColors()
    {
        const int w = 60, h = 40;
        var px = Enumerable.Repeat((byte)90, w * h * 4).ToArray();
        System.Windows.Media.Imaging.BitmapSource Pic() => System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, px, w * 4);
        byte At(System.Windows.Media.Imaging.BitmapSource b, int x, int y)
        {
            var o = new byte[4];
            b.CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), o, 4, 0);
            return o[1];
        }

        var flat = SoftBlur.Apply(Pic(), 10);
        Assert.Equal(90, At(flat, 0, 0));
        Assert.Equal(90, At(flat, w - 1, h - 1));

        for (int y = 18; y < 22; y++) for (int x = 28; x < 32; x++) px[(y * w + x) * 4 + 1] = 250;
        var soft = SoftBlur.Apply(Pic(), 10);
        Assert.InRange(At(soft, 30, 20), 95, 200);
        Assert.InRange(At(soft, 34, 20), 91, 199);
        Assert.Equal(90, At(soft, 5, 5));
    }

    [Fact]
    public void HiddenErrors_AreDescribedOnce()
    {
        static string? Hit(Exception ex) => HandledErrorLog.Describe(ex, new System.Diagnostics.StackTrace());
        string? first = Hit(new IOException("disk\r\nbusy"));
        Assert.Contains("IOException in ZeroAura.Tests.DailyComfortTests", first, StringComparison.Ordinal);
        Assert.EndsWith("disk busy", first, StringComparison.Ordinal);
        Assert.Null(Hit(new IOException("disk busy again")));
        Assert.Null(Hit(new TaskCanceledException()));
    }

    [Fact]
    public async Task Download_GivesUp_WhenTheConnectionGoesQuiet()
    {
        using var silent = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.In);
        await Assert.ThrowsAsync<IOException>(() => AppUpdater.ReadOrGiveUp(silent, new byte[8], TimeSpan.FromMilliseconds(50)));
        Assert.Equal(3, await AppUpdater.ReadOrGiveUp(new MemoryStream(new byte[3]), new byte[8], TimeSpan.FromSeconds(5)));
    }
}
