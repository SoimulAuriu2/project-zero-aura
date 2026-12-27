using ZeroAura.Core.Design;

namespace ZeroAura.Tests;

public sealed class DesignSystemContrastTests
{
    [Theory]
    [InlineData("aura-light")]
    [InlineData("aura-dark")]
    [InlineData("aura-lavender")]
    public void BuiltInThemePalettes_MeetWcagContrastTargets(string themeId)
    {
        var theme = AuraPalettes.GetBuiltInThemes().Single(t => t.Id == themeId);
        var p = theme.Palette;

        Assert.True(ContrastMath.ContrastRatio(p.InkPrimary, p.Canvas) >= 7.0,
            $"{themeId}: InkPrimary ({p.InkPrimary}) on Canvas ({p.Canvas}) must be >= 7.0:1");
        Assert.True(ContrastMath.ContrastRatio(p.InkSecondary, p.Surface) >= 4.5,
            $"{themeId}: InkSecondary ({p.InkSecondary}) on Surface ({p.Surface}) must be >= 4.5:1");
        Assert.True(ContrastMath.ContrastRatio(p.InkMuted, p.Surface) >= 4.5,
            $"{themeId}: InkMuted ({p.InkMuted}) on Surface ({p.Surface}) must be >= 4.5:1");
        Assert.True(ContrastMath.ContrastRatio(p.OnAccentInk, p.AccentPrimary) >= 4.5,
            $"{themeId}: OnAccentInk ({p.OnAccentInk}) on AccentPrimary ({p.AccentPrimary}) must be >= 4.5:1");
    }

    [Fact]
    public void AllOptionalAccentPresets_MeetWcagAaOnBothLightAndDark()
    {
        foreach (var preset in AuraPalettes.AccentPresets)
        {
            double lightRatio = ContrastMath.ContrastRatio(preset.LightOnAccent, preset.LightAccent);
            double darkRatio = ContrastMath.ContrastRatio(preset.DarkOnAccent, preset.DarkAccent);

            Assert.True(lightRatio >= 4.5,
                $"Accent '{preset.Name}' light ratio {lightRatio:F2}:1 is below 4.5:1");
            Assert.True(darkRatio >= 4.5,
                $"Accent '{preset.Name}' dark ratio {darkRatio:F2}:1 is below 4.5:1");
        }
    }
}
