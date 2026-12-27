using System.IO;
using System.Runtime.Serialization.Json;
using ZeroAura.Core.Models;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Tests;

public sealed class DailyDriverTests
{
    [Theory]
    [InlineData(0, true, "Clear sky", "Clear")]
    [InlineData(0, false, "Clear night", "ClearNight")]
    [InlineData(2, true, "Partly cloudy", "PartlyCloudy")]
    [InlineData(3, true, "Overcast", "Cloudy")]
    [InlineData(45, true, "Fog", "Fog")]
    [InlineData(63, true, "Rain", "Rain")]
    [InlineData(73, false, "Snow", "Snow")]
    [InlineData(95, true, "Thunderstorm", "Storm")]
    public void DescribeWmoCode_MapsWeatherConditionsAndIcons(int code, bool isDay, string expectedLabel, string expectedIcon)
    {
        var (label, icon) = WeatherWidgetService.DescribeWmoCode(code, isDay);
        Assert.Equal(expectedLabel, label);
        Assert.Equal(expectedIcon, icon);
    }

    [Fact]
    public void AuraWidgetConfig_RoundTrip_PreservesWeatherAndZeroOpacity()
    {
        var original = new AuraWidgetConfig
        {
            Enabled = true,
            ShowWeather = true,
            WeatherCity = "Cluj-Napoca",
            WeatherX = 120,
            WeatherY = 240,
            Opacity = 0.72,
            WidgetOpacities = new Dictionary<string, double>
            {
                ["DigitalClock"] = 0.0,
                ["Calendar"] = 0.85
            }
        };

        var ser = new DataContractJsonSerializer(typeof(AuraWidgetConfig));
        using var ms = new MemoryStream();
        ser.WriteObject(ms, original);
        ms.Position = 0;
        var roundTripped = (AuraWidgetConfig)ser.ReadObject(ms)!;

        Assert.True(roundTripped.Enabled);
        Assert.True(roundTripped.ShowWeather);
        Assert.Equal("Cluj-Napoca", roundTripped.WeatherCity);
        Assert.Equal(120, roundTripped.WeatherX);
        Assert.Equal(240, roundTripped.WeatherY);
        Assert.Equal(0.72, roundTripped.Opacity);
        Assert.Equal(0.0, roundTripped.GetEffectiveOpacity("DigitalClock"));
        Assert.Equal(0.85, roundTripped.GetEffectiveOpacity("Calendar"));
        Assert.Equal(0.72, roundTripped.GetEffectiveOpacity("Weather"));
    }

    [Theory]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "SPOTIFY")]
    [InlineData("msedge.exe", "MICROSOFT EDGE")]
    [InlineData("Chrome", "CHROME")]
    [InlineData("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", "APPLE MUSIC")]
    [InlineData("vlc.exe", "VLC")]
    [InlineData("", "NOW PLAYING")]
    [InlineData(null, "NOW PLAYING")]
    [InlineData("CustomPlayer_abc123!Main", "CUSTOMPLAYER")]
    public void FormatSourceAppName_FormatsCommonAndCustomAumids(string? aumid, string expected)
    {
        Assert.Equal(expected, WindowsMediaSessionReader.FormatSourceAppName(aumid));
    }

    [Fact]
    public void AuraUserState_SerializationRoundTrip_PreservesDailyDriverAndTaskbarFields()
    {
        var original = new AuraUserState
        {
            ActiveThemeId = "aura-lavender",
            ActiveTaskbarStyle = "FloatingDock",
            TaskbarHideSearch = true,
            TaskbarHideTaskView = false,
            TaskbarHideWidgets = true,
            FloatingDockEnabled = true,
            ReplaceNativeTaskbar = true,
            LaunchAtStartup = true,
            KeepRunningInTray = false,
            AutoPauseInGames = true
        };

        var ser = new DataContractJsonSerializer(typeof(AuraUserState));
        using var ms = new MemoryStream();
        ser.WriteObject(ms, original);
        ms.Position = 0;
        var roundTripped = (AuraUserState)ser.ReadObject(ms)!;

        Assert.Equal("aura-lavender", roundTripped.ActiveThemeId);
        Assert.Equal("FloatingDock", roundTripped.ActiveTaskbarStyle);
        Assert.True(roundTripped.TaskbarHideSearch);
        Assert.False(roundTripped.TaskbarHideTaskView);
        Assert.True(roundTripped.TaskbarHideWidgets);
        Assert.True(roundTripped.FloatingDockEnabled);
        Assert.True(roundTripped.ReplaceNativeTaskbar);
        Assert.True(roundTripped.LaunchAtStartup);
        Assert.False(roundTripped.KeepRunningInTray);
        Assert.True(roundTripped.AutoPauseInGames);
    }
}
