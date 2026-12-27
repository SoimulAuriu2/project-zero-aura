using ZeroAura.Core.Design;
using ZeroAura.Tests.Fakes;
using ZeroAura.ThemeEngine.Appliers;
using ZeroAura.ThemeEngine.Models;
using ZeroAura.ThemeEngine.Services;

namespace ZeroAura.Tests;

public sealed class IconTintAndCursorTests
{
    private static (FakeRegistryStore Reg, IsolatedTestFileSystem Fs, FakeShellNotifier Shell, AuraPaths Paths, ThemeCatalogService Catalog) CreateHarness()
    {
        var reg = new FakeRegistryStore();
        var fs = new IsolatedTestFileSystem();
        var shell = new FakeShellNotifier();
        var paths = new AuraPaths(fs.DataRoot, fs.SharedLockScreenDir, fs.ProjectZeroInstallDir, fs.ProjectZeroIconsDir);
        var catalog = new ThemeCatalogService(fs, ThemeManifestValidationTests.GetAssetsRoot(), paths);
        return (reg, fs, shell, paths, catalog);
    }

    [Fact]
    public void AuraIconTintEngine_PreservesChalkWhiteDeepShadowAndAlpha_ShiftsMidtonesAndMono()
    {
        // Pure white chalk glyph (L >= 0.90) untouched
        AuraIconTintEngine.TintRgbaPixel(248, 251, 254, 255, 145, 0.75, out byte wr, out byte wg, out byte wb);
        Assert.Equal((248, 251, 254), (wr, wg, wb));

        // Deep shadow (L <= 0.08) untouched
        AuraIconTintEngine.TintRgbaPixel(10, 12, 16, 255, 145, 0.75, out byte sr, out byte sg, out byte sb);
        Assert.Equal((10, 12, 16), (sr, sg, sb));

        // Transparent pixel untouched
        AuraIconTintEngine.TintRgbaPixel(92, 130, 176, 0, 145, 0.75, out byte ar, out byte ag, out byte ab);
        Assert.Equal((92, 130, 176), (ar, ag, ab));

        // Anodized slate-blue midtone (#5C82B0) shifts strongly toward emerald green (hue 150)
        AuraIconTintEngine.TintRgbaPixel(0x5C, 0x82, 0xB0, 255, 150, 0.75, out byte er, out byte eg, out byte eb);
        Assert.True(eg > er && eg > eb, $"Expected green dominant after emerald tint, got ({er},{eg},{eb})");

        // Monochrome titanium tint (#808080, sat=0) desaturates midtone cleanly
        AuraIconTintEngine.TryParseTintHex("#808080", out double mh, out double ms, out _, out _, out _);
        AuraIconTintEngine.TintRgbaPixel(0x5C, 0x82, 0xB0, 255, mh, ms, out byte mr, out byte mg, out byte mb);
        int chroma = Math.Max(mr, Math.Max(mg, mb)) - Math.Min(mr, Math.Min(mg, mb));
        Assert.True(chroma <= 8, $"Expected near-monochrome pixel, chroma={chroma}");
    }

    [Fact]
    public void IconTintApplier_RecolorsRealMultiFrameFolderIco_PreservingValidHeader()
    {
        string icoPath = Path.Combine(ThemeManifestValidationTests.GetAssetsRoot(), "icons", "aura-default", "folder.ico");
        Assert.True(File.Exists(icoPath));

        byte[] raw = File.ReadAllBytes(icoPath);
        byte[] tinted = IconTintApplier.TintIcoBytes(raw, "#8E7CC3");

        Assert.True(tinted.Length > 64);
        Assert.Equal(0, BitConverter.ToUInt16(tinted, 0));
        Assert.Equal(1, BitConverter.ToUInt16(tinted, 2));
        Assert.Equal(BitConverter.ToUInt16(raw, 4), BitConverter.ToUInt16(tinted, 4));
    }

    [Fact]
    public void IconPackApplier_ElevatedWritesAndCleansHklmShellIcons_AndStripsZoneIdentifier()
    {
        var (reg, fs, shell, paths, catalog) = CreateHarness();
        using (fs)
        {
            shell.IsElevated = true;
            reg.AllowHklmWrites = true;
            var manifest = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;

            var rec1 = new TransactionRecorder(reg, fs, "snap1", "aura-dark", "elevated apply");
            IconPackApplier.Apply(rec1, reg, fs, shell, paths, catalog, manifest,
                new ThemeApplyOptions { ApplyIcons = true, IconModeOverride = Core.Models.AuraIconMode.ZeroAura, IconTintHexOverride = "#34D399" },
                out _);

            Assert.True(reg.Read("HKLM", IconPackApplier.ShellIconsKey, "3").Exists);
            Assert.True(reg.Read("HKLM", IconPackApplier.ShellIconsKey, "17").Exists);
            Assert.NotEmpty(shell.StrippedZonePaths);
            Assert.True(fs.DirectoryExists(Path.Combine(paths.InstalledIconsDir, "aura-default", "Originals")));

            var rec2 = new TransactionRecorder(reg, fs, "snap2", "aura-dark", "restore stock");
            IconPackApplier.Apply(rec2, reg, fs, shell, paths, catalog, manifest,
                new ThemeApplyOptions { ApplyIcons = true, IconModeOverride = Core.Models.AuraIconMode.WindowsDefault },
                out _);

            Assert.False(reg.Read("HKLM", IconPackApplier.ShellIconsKey, "3").Exists);
            Assert.False(reg.Read("HKLM", IconPackApplier.ShellIconsKey, "17").Exists);
        }
    }

    [Fact]
    public void CursorApplier_MapsLegacyAuraSchemesToJepriConcept_AndRestores()
    {
        var (reg, fs, shell, paths, catalog) = CreateHarness();
        using (fs)
        {
            var manifest = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;

            var rec = new TransactionRecorder(reg, fs, "cur1", "aura-dark", "apply legacy dark");
            string applied = CursorApplier.Apply(rec, reg, fs, shell, paths, catalog, manifest,
                new ThemeApplyOptions { ApplyCursors = true, CursorSchemeOverride = "AuraDark" });

            Assert.Equal("W11ConceptDark", applied);
            Assert.Equal(1, shell.CursorRefreshCount);
            Assert.Equal(1, reg.Read("HKCU", CursorApplier.CursorsKey, "Scheme Source").Value);
            Assert.True(reg.Read("HKCU", CursorApplier.CursorsKey, "Arrow").Value?.ToString()?.Contains("w11-concept-dark") == true);

            var recLight = new TransactionRecorder(reg, fs, "cur1b", "aura-light", "apply legacy light");
            string appliedLight = CursorApplier.Apply(recLight, reg, fs, shell, paths, catalog, manifest,
                new ThemeApplyOptions { ApplyCursors = true, CursorSchemeOverride = "AuraLight" });

            Assert.Equal("W11ConceptLight", appliedLight);
            Assert.True(reg.Read("HKCU", CursorApplier.CursorsKey, "Arrow").Value?.ToString()?.Contains("w11-concept-light") == true);

            var recReset = new TransactionRecorder(reg, fs, "cur2", "aura-dark", "reset cursors");
            string reset = CursorApplier.Apply(recReset, reg, fs, shell, paths, catalog, manifest,
                new ThemeApplyOptions { ApplyCursors = true, CursorSchemeOverride = "WindowsDefault" });

            Assert.Equal("WindowsDefault", reset);
            Assert.Equal(0, reg.Read("HKCU", CursorApplier.CursorsKey, "Scheme Source").Value);
            Assert.Equal("", reg.Read("HKCU", CursorApplier.CursorsKey, "Arrow").Value);
        }
    }

    [Theory]
    [InlineData("W11ConceptDark", "w11-concept-dark")]
    [InlineData("W11ConceptLight", "w11-concept-light")]
    public void CursorApplier_StagesAll17JepriConceptCursorsIncludingAni_AndRestores(string scheme, string folder)
    {
        var (reg, fs, shell, paths, catalog) = CreateHarness();
        using (fs)
        {
            var manifest = catalog.LoadAllThemes().Themes.Single(t => t.Manifest.Id == "aura-dark").Manifest;

            var rec = new TransactionRecorder(reg, fs, "cur-j1", "aura-dark", "apply jepri cursors");
            string applied = CursorApplier.Apply(rec, reg, fs, shell, paths, catalog, manifest,
                new ThemeApplyOptions { ApplyCursors = true, CursorSchemeOverride = scheme });

            Assert.Equal(scheme, applied);
            string targetDir = Path.Combine(paths.InstalledCursorsDir, folder);
            int curCount = fs.EnumerateFiles(targetDir, "*.cur").Count;
            int aniCount = fs.EnumerateFiles(targetDir, "*.ani").Count;
            Assert.Equal(15, curCount);
            Assert.Equal(2, aniCount);
            Assert.EndsWith("wait.ani", reg.Read("HKCU", CursorApplier.CursorsKey, "Wait").Value?.ToString() ?? "");
            Assert.EndsWith("appstarting.ani", reg.Read("HKCU", CursorApplier.CursorsKey, "AppStarting").Value?.ToString() ?? "");
            Assert.EndsWith("crosshair.cur", reg.Read("HKCU", CursorApplier.CursorsKey, "Crosshair").Value?.ToString() ?? "");
            Assert.True(reg.Read("HKCU", CursorApplier.CursorsKey, "NWPen").Exists);
            Assert.True(reg.Read("HKCU", CursorApplier.CursorsKey, "Person").Exists);
            Assert.True(reg.Read("HKCU", CursorApplier.CursorsKey, "Pin").Exists);

            var recReset = new TransactionRecorder(reg, fs, "cur-j2", "aura-dark", "reset jepri cursors");
            string reset = CursorApplier.Apply(recReset, reg, fs, shell, paths, catalog, manifest,
                new ThemeApplyOptions { ApplyCursors = true, CursorSchemeOverride = "WindowsDefault" });

            Assert.Equal("WindowsDefault", reset);
            Assert.Equal("", reg.Read("HKCU", CursorApplier.CursorsKey, "Pin").Value);
            Assert.Equal("", reg.Read("HKCU", CursorApplier.CursorsKey, "Wait").Value);
        }
    }
}
