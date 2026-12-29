using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using ZeroAura.Core.Design;
using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.UI.Shared.Controls;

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
}
