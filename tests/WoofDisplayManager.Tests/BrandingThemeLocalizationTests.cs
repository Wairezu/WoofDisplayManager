using System.Xml.Linq;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class BrandingThemeLocalizationTests
{
    [Fact]
    public void LocalizationDictionaries_HaveExactKeyParityBetweenItalianAndEnglish()
    {
        string repoRoot = LocateRepoRoot();
        string itPath = Path.Combine(repoRoot, "src", "WoofDisplayManager.App", "Resources", "Strings.it.xaml");
        string enPath = Path.Combine(repoRoot, "src", "WoofDisplayManager.App", "Resources", "Strings.en.xaml");

        Assert.True(File.Exists(itPath), $"Missing {itPath}");
        Assert.True(File.Exists(enPath), $"Missing {enPath}");

        var itMap = ParseResourceStrings(itPath);
        var enMap = ParseResourceStrings(enPath);

        Assert.NotEmpty(itMap);
        Assert.NotEmpty(enMap);

        var missingInEn = itMap.Keys.Except(enMap.Keys).OrderBy(k => k).ToList();
        var missingInIt = enMap.Keys.Except(itMap.Keys).OrderBy(k => k).ToList();

        Assert.True(missingInEn.Count == 0, $"Keys present in Strings.it.xaml but missing in Strings.en.xaml: {string.Join(", ", missingInEn)}");
        Assert.True(missingInIt.Count == 0, $"Keys present in Strings.en.xaml but missing in Strings.it.xaml: {string.Join(", ", missingInIt)}");

        foreach (var (k, v) in itMap)
            Assert.False(string.IsNullOrWhiteSpace(v), $"Italian localization value for '{k}' is empty.");
        foreach (var (k, v) in enMap)
            Assert.False(string.IsNullOrWhiteSpace(v), $"English localization value for '{k}' is empty.");
    }

    [Theory]
    [InlineData(AppTheme.LemonViolet, false, AppTheme.LemonViolet, false)]
    [InlineData(AppTheme.Dark, false, AppTheme.Dark, false)]
    [InlineData(AppTheme.Light, false, AppTheme.Light, true)]
    [InlineData(AppTheme.System, true, AppTheme.Light, true)]
    [InlineData(AppTheme.System, false, AppTheme.Dark, false)]
    [InlineData(AppTheme.Amoled, false, AppTheme.Amoled, false)]
    [InlineData(AppTheme.Midnight, false, AppTheme.Midnight, false)]
    [InlineData(AppTheme.WoofCyber, false, AppTheme.WoofCyber, false)]
    public void ThemePaletteResolver_ResolvesAllSevenThemesAccurately(
        AppTheme requested, bool systemLight, AppTheme expectedResolved, bool expectedIsLight)
    {
        var palette = ThemePaletteResolver.GetPalette(requested, systemLight);

        Assert.Equal(expectedResolved, palette.ResolvedTheme);
        Assert.Equal(expectedIsLight, palette.IsLight);
        Assert.StartsWith("#", palette.SurfaceHex);
        Assert.StartsWith("#", palette.CardHex);
        Assert.StartsWith("#", palette.TextHex);
        Assert.StartsWith("#", palette.AccentHex);
        Assert.StartsWith("#", palette.AccentHoverHex);
        Assert.StartsWith("#", palette.AccentForegroundHex);
        Assert.StartsWith("#", palette.GraphBgHex);

        if (requested == AppTheme.LemonViolet)
        {
            Assert.Equal("#120E1B", palette.SurfaceHex);
            Assert.Equal("#1C152B", palette.CardHex);
            Assert.Equal("#241B38", palette.InnerCardHex);
            Assert.Equal("#3A2C59", palette.BorderHex);
            Assert.Equal("#F4F738", palette.AccentHex);
            Assert.Equal("#120E1B", palette.AccentForegroundHex); // Dark violet text on Lemon Yellow (never white!)
            Assert.Equal("#9D4EDD", palette.SecondaryAccentHex);
            Assert.Equal("#F7F5FF", palette.TextHex);
            Assert.Equal("#B6ACD0", palette.MutedTextHex);
        }

        if (requested == AppTheme.Amoled)
            Assert.Equal("#000000", palette.SurfaceHex);

        if (requested == AppTheme.WoofCyber)
            Assert.NotEqual(palette.AccentHex, palette.SecondaryAccentHex);
    }

    [Fact]
    public void AppConfig_DefaultsToLemonVioletThemeAndLemonLcdAccent()
    {
        var cfg = new AppConfig();
        Assert.Equal(AppTheme.LemonViolet, cfg.General.Theme);
        Assert.Equal("it", cfg.General.Language);
        Assert.Equal("#F4F738", cfg.Display.AccentColorHex);
        Assert.Equal(DisplayRotation.Rotate90, cfg.Display.Rotation);
    }

    [Fact]
    public void AppIconAssets_ExistWithMultiResolutionIcoDirectory()
    {
        string repoRoot = LocateRepoRoot();
        string pngPath = Path.Combine(repoRoot, "src", "WoofDisplayManager.App", "Assets", "WoofDisplayHub.png");
        string icoPath = Path.Combine(repoRoot, "src", "WoofDisplayManager.App", "Assets", "WoofDisplayHub.ico");

        Assert.True(File.Exists(pngPath), $"Missing {pngPath}");
        Assert.True(File.Exists(icoPath), $"Missing {icoPath}");

        byte[] icoBytes = File.ReadAllBytes(icoPath);
        Assert.True(icoBytes.Length > 6 + 6 * 16);

        ushort reserved = BitConverter.ToUInt16(icoBytes, 0);
        ushort type = BitConverter.ToUInt16(icoBytes, 2);
        ushort count = BitConverter.ToUInt16(icoBytes, 4);

        Assert.Equal(0, reserved);
        Assert.Equal(1, type); // ICO
        Assert.Equal(6, count);

        var sizes = new HashSet<int>();
        for (int i = 0; i < count; i++)
        {
            int entryOffset = 6 + i * 16;
            int w = icoBytes[entryOffset] == 0 ? 256 : icoBytes[entryOffset];
            int h = icoBytes[entryOffset + 1] == 0 ? 256 : icoBytes[entryOffset + 1];
            Assert.Equal(w, h);
            sizes.Add(w);
        }

        Assert.Equal(new HashSet<int> { 16, 32, 48, 64, 128, 256 }, sizes);
    }

    [Fact]
    public void ConfigService_MigratesLegacyWoofDisplayManagerConfigTransparently()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"wdh_migrate_{Guid.NewGuid():N}");
        string legacyDir = Path.Combine(tempRoot, "WoofDisplayManager");
        string newDir = Path.Combine(tempRoot, "WoofDisplayHub");
        string legacyFile = Path.Combine(legacyDir, "config.json");
        string newFile = Path.Combine(newDir, "config.json");

        try
        {
            // Seed legacy v0.2.x configuration
            var legacySvc = new ConfigService(legacyFile);
            legacySvc.Update(c =>
            {
                c.Display.BrightnessPercent = 65;
                c.Display.Rotation = DisplayRotation.Rotate180;
                c.Weather.CityName = "Torino";
                c.Fans.EmergencyTemperatureC = 82f;
            });

            // Initialize new WoofDisplayHub ConfigService pointing to non-existent newFile + existing legacyFile
            var migratedSvc = new ConfigService(newFile, legacyFile);

            Assert.True(migratedSvc.WasMigratedFromLegacy);
            Assert.True(File.Exists(newFile));
            Assert.Equal(65, migratedSvc.Current.Display.BrightnessPercent);
            Assert.Equal(DisplayRotation.Rotate180, migratedSvc.Current.Display.Rotation);
            Assert.Equal("Torino", migratedSvc.Current.Weather.CityName);
            Assert.Equal(82f, migratedSvc.Current.Fans.EmergencyTemperatureC);
            // Defaults for new v0.3.0 properties
            Assert.Equal("it", migratedSvc.Current.General.Language);
            Assert.Equal(AppTheme.LemonViolet, migratedSvc.Current.General.Theme);
            Assert.Equal(1000, migratedSvc.Current.General.SensorPollIntervalMs);

            // Re-opening should NOT re-migrate or overwrite new config changes
            migratedSvc.Update(c => c.General.Language = "en");
            var reopened = new ConfigService(newFile, legacyFile);
            Assert.False(reopened.WasMigratedFromLegacy);
            Assert.Equal("en", reopened.Current.General.Language);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void StartupTaskService_UsesWoofDisplayHubTaskName()
    {
        Assert.Equal("WoofDisplayHub_AutoStart", StartupTaskService.TaskName);
        Assert.Equal("WoofDisplayManager_AutoStart", StartupTaskService.LegacyTaskName);
        string xml = StartupTaskService.BuildTaskXml(@"C:\Apps\WoofDisplayManager.exe", true, @"PC\User");
        Assert.Contains("WoofDisplayHub", xml);
    }

    [Fact]
    public void ConfigService_PersistsAndNormalizesThreeArgbCustomColorPresets()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"wdh_argb_presets_{Guid.NewGuid():N}");
        string cfgFile = Path.Combine(tempRoot, "config.json");

        try
        {
            var svc = new ConfigService(cfgFile);
            var defaults = svc.Current.Argb.EnsureCustomColorPresets();
            Assert.Equal(["#F4F738", "#9D4EDD", "#00F0FF"], defaults);

            svc.Update(c =>
            {
                var p = c.Argb.EnsureCustomColorPresets();
                p[0] = "#FF1122";
                p[1] = "#33CC44";
                p[2] = "#5566FF";
            });

            var reloaded = new ConfigService(cfgFile);
            Assert.Equal(["#FF1122", "#33CC44", "#5566FF"], reloaded.Current.Argb.EnsureCustomColorPresets());

            // Verify short/corrupt arrays safely pad back to 3 entries
            var partial = new ArgbConfig { CustomColorPresets = ["#ABCDEF"] };
            Assert.Equal(["#ABCDEF", "#9D4EDD", "#00F0FF"], partial.EnsureCustomColorPresets());
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void LocalizationDictionaries_UseRenamedDisplayModesAndIncludeDisplayTooltips()
    {
        string repoRoot = LocateRepoRoot();
        var itMap = ParseResourceStrings(Path.Combine(repoRoot, "src", "WoofDisplayManager.App", "Resources", "Strings.it.xaml"));
        var enMap = ParseResourceStrings(Path.Combine(repoRoot, "src", "WoofDisplayManager.App", "Resources", "Strings.en.xaml"));

        foreach (var map in new[] { itMap, enMap })
        {
            Assert.Contains("Gaming Stats", map["Str_TrayModeGaming"]);
            Assert.Contains("Music", map["Str_TrayModeMusic"]);
            Assert.Contains("Ambient Weather", map["Str_TrayModeAmbient"]);

            Assert.False(string.IsNullOrWhiteSpace(map["Str_TipShowRamGb"]));
            Assert.False(string.IsNullOrWhiteSpace(map["Str_TipRtssFallback"]));
            Assert.False(string.IsNullOrWhiteSpace(map["Str_TipInvertRgb565"]));
            Assert.False(string.IsNullOrWhiteSpace(map["Str_TipMockMode"]));
        }
    }

    [Fact]
    public void AllXamlResourceDictionaries_HaveNoDuplicateKeys_InAnyFileOrMergedAppDictionary()
    {
        string repoRoot = LocateRepoRoot();
        string appDir = Path.Combine(repoRoot, "src", "WoofDisplayManager.App");
        string[] xamlFiles = Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories);

        Assert.NotEmpty(xamlFiles);

        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        var topLevelKeysByFile = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (string xamlPath in xamlFiles)
        {
            string relPath = Path.GetRelativePath(repoRoot, xamlPath).Replace('\\', '/');
            var doc = XDocument.Load(xamlPath);
            Assert.NotNull(doc.Root);

            // Inspect every ResourceDictionary node (standalone ResourceDictionary files AND inline *.Resources)
            var dictNodes = doc.Descendants()
                .Where(e => e.Name.LocalName == "ResourceDictionary" || e.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal))
                .ToList();

            foreach (var dictNode in dictNodes)
            {
                var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                var duplicates = new List<string>();

                foreach (var child in dictNode.Elements())
                {
                    if (child.Name.LocalName == "ResourceDictionary.MergedDictionaries")
                        continue;

                    string? key = child.Attribute(xNs + "Key")?.Value;
                    if (string.IsNullOrEmpty(key))
                        continue;

                    if (!seenKeys.Add(key))
                        duplicates.Add(key);
                }

                Assert.True(
                    duplicates.Count == 0,
                    $"Duplicate x:Key(s) in '{relPath}' (<{dictNode.Name.LocalName}>): {string.Join(", ", duplicates.Distinct())}");

                if (dictNode == doc.Root || (dictNode.Parent?.Name.LocalName == "Application.Resources"))
                {
                    topLevelKeysByFile[relPath] = seenKeys;
                }
            }
        }

        // Verify App.xaml has no x:Key collisions with merged Strings.*.xaml dictionaries
        Assert.True(topLevelKeysByFile.TryGetValue("src/WoofDisplayManager.App/App.xaml", out var appKeys));
        foreach (string langRel in new[]
        {
            "src/WoofDisplayManager.App/Resources/Strings.it.xaml",
            "src/WoofDisplayManager.App/Resources/Strings.en.xaml"
        })
        {
            Assert.True(topLevelKeysByFile.TryGetValue(langRel, out var langKeys), $"Missing parsed dictionary for {langRel}");
            Assert.NotEmpty(langKeys!);
            var overlap = appKeys!.Intersect(langKeys!, StringComparer.Ordinal).OrderBy(k => k).ToList();
            Assert.True(
                overlap.Count == 0,
                $"x:Key collision between App.xaml and '{langRel}': {string.Join(", ", overlap)}");
        }
    }

    private static Dictionary<string, string> ParseResourceStrings(string xamlPath)
    {
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        var doc = XDocument.Load(xamlPath);
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var el in doc.Root?.Elements() ?? Enumerable.Empty<XElement>())
        {
            var key = el.Attribute(xNs + "Key")?.Value;
            if (!string.IsNullOrEmpty(key))
            {
                Assert.True(
                    dict.TryAdd(key, el.Value),
                    $"Duplicate x:Key '{key}' detected in '{Path.GetFileName(xamlPath)}'.");
            }
        }
        return dict;
    }

    private static string LocateRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WoofDisplayManager.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate WoofDisplayManager.sln above test output directory.");
    }
}
