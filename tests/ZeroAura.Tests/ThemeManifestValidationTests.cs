using ZeroAura.Core.Design;
using ZeroAura.Core.Models;
using ZeroAura.Core.Serialization;
using ZeroAura.Core.Validation;

namespace ZeroAura.Tests;

public sealed class ThemeManifestValidationTests
{
    internal static string GetAssetsRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "assets");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "wallpapers", "wallpapers.json")))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate Zero Aura assets directory.");
    }

    [Theory]
    [InlineData("aura-light")]
    [InlineData("aura-dark")]
    [InlineData("aura-lavender")]
    public void DiskThemeManifest_ValidatesWithAllAssetsPresent(string themeId)
    {
        string assetsRoot = GetAssetsRoot();
        string manifestPath = Path.Combine(assetsRoot, "themes", themeId, "theme.json");
        Assert.True(File.Exists(manifestPath), $"Missing manifest: {manifestPath}");

        var manifest = AuraJson.ReadFile<AuraThemeManifest>(manifestPath);
        var result = ThemeManifestValidator.Validate(manifest, assetsRoot);

        Assert.True(result.IsValid, string.Join(" | ", result.Errors));
        Assert.Equal(themeId, manifest.Id);
    }

    [Theory]
    [InlineData("../evil.png")]
    [InlineData("wallpapers/../../secret.png")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData("/etc/passwd")]
    [InlineData("scripts/payload.ps1")]
    [InlineData("hooks/run.bat")]
    [InlineData("theme.dll")]
    public void UnsafeAssetPath_IsRejected(string badPath)
    {
        var manifest = AuraPalettes.CreateAuraDarkManifest();
        manifest.Assets.DesktopWallpaper4K = badPath;

        var result = ThemeManifestValidator.Validate(manifest);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void InvalidHexAndIdAndBuild_AreRejected()
    {
        var manifest = AuraPalettes.CreateAuraLightManifest();
        manifest.Id = "Aura Light!";
        manifest.SupportedWindowsMinBuild = 19045;
        manifest.Palette.AccentPrimary = "#ZZZZZZ";

        var result = ThemeManifestValidator.Validate(manifest);
        Assert.False(result.IsValid);
        Assert.True(result.Errors.Count >= 3);
    }

    [Fact]
    public void MissingAssetFile_IsRejectedWhenAssetsRootProvided()
    {
        string assetsRoot = GetAssetsRoot();
        var manifest = AuraPalettes.CreateAuraDarkManifest();
        manifest.Assets.PreviewImage = "themes/aura-dark/does-not-exist.png";

        var result = ThemeManifestValidator.Validate(manifest, assetsRoot);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("not found", StringComparison.OrdinalIgnoreCase));
    }
}
