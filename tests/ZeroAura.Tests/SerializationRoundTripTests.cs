using ZeroAura.Core.Design;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;

namespace ZeroAura.Tests;

public sealed class SerializationRoundTripTests
{
    [Fact]
    public void ThemeManifest_RoundTripsCleanly()
    {
        var original = AuraPalettes.CreateAuraLavenderManifest();
        string json = AuraJson.Serialize(original);
        var copy = AuraJson.Deserialize<AuraThemeManifest>(json);

        Assert.Equal(original.Id, copy.Id);
        Assert.Equal(original.Name, copy.Name);
        Assert.Equal(original.Palette.AccentPrimary, copy.Palette.AccentPrimary);
        Assert.Equal(original.Assets.DesktopWallpaper4K, copy.Assets.DesktopWallpaper4K);
        Assert.Equal(original.Preferences.CornerRadius, copy.Preferences.CornerRadius);
    }

    [Fact]
    public void RestorationSnapshot_RoundTripsCleanly()
    {
        var snapshot = new RestorationSnapshot
        {
            SnapshotId = "snap-20261227-001",
            CreatedUtc = "2026-12-27T05:00:00Z",
            ThemeId = "aura-dark",
            Description = "Before applying Aura Dark",
            RegistryBackups =
            [
                new RegistryValueBackup
                {
                    Hive = "HKCU",
                    KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    ValueName = "AppsUseLightTheme",
                    ValueKind = "DWord",
                    Existed = true,
                    PreviousValue = "1",
                    AppliedValue = "0"
                }
            ],
            InstalledFiles =
            [
                new FileAssetRecord
                {
                    DestinationPath = @"C:\Windows\Web\ZeroAura\Wallpapers\obsidian.png",
                    Sha256 = "abc123",
                    CreatedByZeroAura = true
                }
            ]
        };

        string json = AuraJson.Serialize(snapshot);
        var copy = AuraJson.Deserialize<RestorationSnapshot>(json);

        Assert.Equal(snapshot.SnapshotId, copy.SnapshotId);
        Assert.Single(copy.RegistryBackups);
        Assert.Single(copy.InstalledFiles);
        Assert.Equal("1", copy.RegistryBackups[0].PreviousValue);
    }
}
