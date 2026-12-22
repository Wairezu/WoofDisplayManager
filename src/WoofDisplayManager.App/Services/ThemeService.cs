using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;
using Wpf.Ui.Appearance;

namespace WoofDisplayManager.App.Services;

/// <summary>
/// Runtime reactive theme engine supporting Lemon &amp; Violet (default), Dark, Light,
/// System (Windows live detection), AMOLED, Midnight, and Woof Cyber with zero ResourceDictionary leaks.
/// </summary>
public sealed class ThemeService : IDisposable
{
    private const string ThemeMarkerKey = "__WoofDisplayHub_ThemeDict";
    private ResourceDictionary? _activeThemeDict;
    private bool _disposed;

    public AppTheme RequestedTheme { get; private set; } = AppTheme.LemonViolet;
    public AppColorMode ActiveColorMode { get; private set; } = AppColorMode.WoofOriginal;
    public ThemePalette CurrentPalette { get; private set; } = ThemePaletteResolver.GetPalette(AppTheme.LemonViolet);

    public event EventHandler<ThemePalette>? ThemeChanged;

    public ThemeService()
    {
        if (OperatingSystem.IsWindows())
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }
    }

    public void ApplyTheme(AppTheme theme)
    {
        RequestedTheme = theme;
        bool systemLight = IsWindowsLightThemeEnabled();
        var palette = ThemePaletteResolver.GetPalette(theme, systemLight);
        ApplyResolvedPalette(palette);
    }

    public void ApplyAppColorMode(AppColorMode colorMode, LcdThemeStyle lcdTheme, string? userAccentHex = null)
    {
        ActiveColorMode = colorMode;
        var palette = ThemePaletteResolver.GetPaletteForAppColorMode(colorMode, lcdTheme, userAccentHex);
        RequestedTheme = palette.ResolvedTheme;
        ApplyResolvedPalette(palette);
    }

    private void ApplyResolvedPalette(ThemePalette palette)
    {
        CurrentPalette = palette;

        var app = Application.Current;
        if (app is null)
        {
            ThemeChanged?.Invoke(this, palette);
            return;
        }

        try
        {
            var wpfUiTheme = palette.IsLight ? ApplicationTheme.Light : ApplicationTheme.Dark;
            ApplicationThemeManager.Apply(wpfUiTheme);
            ApplicationAccentColorManager.Apply(ParseColor(palette.AccentHex), wpfUiTheme);
        }
        catch
        {
            // Ignore WPF-UI theme sync errors during early startup
        }

        var dict = BuildBrushDictionary(palette);
        var merged = app.Resources.MergedDictionaries;

        if (_activeThemeDict is not null)
        {
            merged.Remove(_activeThemeDict);
        }
        else
        {
            for (int i = merged.Count - 1; i >= 0; i--)
            {
                if (merged[i].Contains(ThemeMarkerKey))
                    merged.RemoveAt(i);
            }
        }

        merged.Add(dict);
        _activeThemeDict = dict;
        ThemeChanged?.Invoke(this, palette);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (RequestedTheme != AppTheme.System)
            return;

        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
        {
            Application.Current?.Dispatcher.BeginInvoke(() => ApplyTheme(AppTheme.System));
        }
    }

    private static bool IsWindowsLightThemeEnabled()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int val)
                return val != 0;
        }
        catch
        {
            // Default to Dark if registry inaccessible
        }

        return false;
    }

    private static ResourceDictionary BuildBrushDictionary(ThemePalette p)
    {
        var accentBrush = CreateFrozenBrush(p.AccentHex);
        var accentHoverBrush = CreateFrozenBrush(p.AccentHoverHex);
        var accentFgBrush = CreateFrozenBrush(p.AccentForegroundHex);
        var secondaryAccentBrush = CreateFrozenBrush(p.SecondaryAccentHex);
        var borderBrush = CreateFrozenBrush(p.BorderHex);

        var dict = new ResourceDictionary
        {
            [ThemeMarkerKey] = true,
            ["AppSurfaceBrush"] = CreateFrozenBrush(p.SurfaceHex),
            ["AppSidebarBrush"] = CreateFrozenBrush(p.SidebarHex),
            ["AppCardBrush"] = CreateFrozenBrush(p.CardHex),
            ["AppInnerCardBrush"] = CreateFrozenBrush(p.InnerCardHex),
            ["AppBorderBrush"] = borderBrush,
            ["AppAccentBrush"] = accentBrush,
            ["AppAccentHoverBrush"] = accentHoverBrush,
            ["AppAccentForegroundBrush"] = accentFgBrush,
            ["AppSecondaryAccentBrush"] = secondaryAccentBrush,
            ["AppTextBrush"] = CreateFrozenBrush(p.TextHex),
            ["AppMutedTextBrush"] = CreateFrozenBrush(p.MutedTextHex),
            ["AppBannerBgBrush"] = CreateFrozenBrush(p.BannerBgHex),
            ["AppGraphBgBrush"] = CreateFrozenBrush(p.GraphBgHex),
            ["AppGraphGridBrush"] = CreateFrozenBrush(p.GraphGridHex),
            ["AppGraphAreaBrush"] = CreateFrozenBrush(p.GraphAreaHex),
            ["AppGraphTooltipBgBrush"] = CreateFrozenBrush(p.GraphTooltipBgHex),

            // WPF-UI accent overrides so Primary buttons, sliders, toggles, and focus rings
            // match the active theme with guaranteed high-contrast foreground text (e.g. #120E1B on Lemon Yellow)
            ["AccentFillColorDefaultBrush"] = accentBrush,
            ["AccentFillColorSecondaryBrush"] = accentHoverBrush,
            ["AccentFillColorTertiaryBrush"] = accentHoverBrush,
            ["TextOnAccentFillColorPrimaryBrush"] = accentFgBrush,
            ["TextOnAccentFillColorSecondaryBrush"] = accentFgBrush,
            ["AccentTextFillColorPrimaryBrush"] = accentBrush,
            ["AccentTextFillColorSecondaryBrush"] = secondaryAccentBrush,
            ["ControlStrokeColorOnAccentDefaultBrush"] = borderBrush
        };
        return dict;
    }

    private static Color ParseColor(string hex) =>
        (Color)ColorConverter.ConvertFromString(hex);

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var brush = new SolidColorBrush(ParseColor(hex));
        brush.Freeze();
        return brush;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (OperatingSystem.IsWindows())
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }
    }
}
