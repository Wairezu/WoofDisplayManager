using System.Windows;

namespace WoofDisplayManager.App.Services;

/// <summary>
/// Runtime reactive localization switcher (IT / EN) swapping a single tagged WPF ResourceDictionary
/// with zero memory leaks and no application restart required.
/// </summary>
public sealed class LocalizationService
{
    private const string LocalizationMarkerKey = "__WoofDisplayHub_LocalizationDict";
    private ResourceDictionary? _activeDictionary;

    public string CurrentLanguage { get; private set; } = "it";

    public event EventHandler<string>? LanguageChanged;

    public void ApplyLanguage(string? languageCode)
    {
        string normalized = string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "it";
        CurrentLanguage = normalized;

        var app = Application.Current;
        if (app is null)
        {
            LanguageChanged?.Invoke(this, normalized);
            return;
        }

        var uri = new Uri($"Resources/Strings.{normalized}.xaml", UriKind.Relative);
        var newDict = new ResourceDictionary { Source = uri };
        newDict[LocalizationMarkerKey] = true;

        var merged = app.Resources.MergedDictionaries;
        if (_activeDictionary is not null)
        {
            merged.Remove(_activeDictionary);
        }
        else
        {
            // Remove any initial Strings dictionary loaded from App.xaml
            for (int i = merged.Count - 1; i >= 0; i--)
            {
                var src = merged[i].Source?.OriginalString;
                if ((src is not null && src.Contains("Resources/Strings.", StringComparison.OrdinalIgnoreCase))
                    || merged[i].Contains(LocalizationMarkerKey))
                {
                    merged.RemoveAt(i);
                }
            }
        }

        merged.Add(newDict);
        _activeDictionary = newDict;
        LanguageChanged?.Invoke(this, normalized);
    }

    public string GetString(string key, string fallback = "")
    {
        var app = Application.Current;
        if (app?.TryFindResource(key) is string str)
            return str;
        return string.IsNullOrEmpty(fallback) ? key : fallback;
    }
}
