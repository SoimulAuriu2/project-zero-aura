using System.Windows;
using ZeroAura.Core.Models;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Hot-swaps the active Zero Aura WPF ResourceDictionary (Aura Light, Aura Dark, Aura Lavender)
/// without restarting the application.
/// </summary>
public static class AuraThemeManager
{
    private const string ThemeMarkerPrefix = "/ZeroAura.UI.Shared;component/Themes/Aura";

    public static string CurrentThemeId { get; private set; } = "aura-dark";

    public static void ApplyTheme(
        ResourceDictionary appResources,
        string themeId,
        Window? targetWindow = null,
        AuraBackdropMode backdropMode = AuraBackdropMode.Mica,
        bool reducedTransparency = false,
        bool reducedMotion = false)
    {
        if (appResources == null)
        {
            return;
        }

        AuraMotion.ReducedMotionEnabled = reducedMotion;

        string normalized = (themeId ?? "aura-dark").Trim().ToLowerInvariant();
        string fileName = normalized switch
        {
            "aura-light" => "AuraLight.xaml",
            "aura-lavender" => "AuraLavender.xaml",
            _ => "AuraDark.xaml"
        };
        bool isDark = fileName == "AuraDark.xaml";
        CurrentThemeId = normalized switch
        {
            "aura-light" => "aura-light",
            "aura-lavender" => "aura-lavender",
            _ => "aura-dark"
        };

        var newThemeDict = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/ZeroAura.UI.Shared;component/Themes/{fileName}", UriKind.Absolute)
        };

        // Replace existing palette dictionary while preserving AuraBaseStyles.xaml
        int replaceIdx = -1;
        for (int i = 0; i < appResources.MergedDictionaries.Count; i++)
        {
            var src = appResources.MergedDictionaries[i].Source?.OriginalString ?? string.Empty;
            if (src.IndexOf(ThemeMarkerPrefix, StringComparison.OrdinalIgnoreCase) >= 0 &&
                !src.EndsWith("AuraBaseStyles.xaml", StringComparison.OrdinalIgnoreCase))
            {
                replaceIdx = i;
                break;
            }
        }

        if (replaceIdx >= 0)
        {
            appResources.MergedDictionaries[replaceIdx] = newThemeDict;
        }
        else
        {
            appResources.MergedDictionaries.Insert(0, newThemeDict);
        }

        // Ensure base styles are loaded once after palette dictionary
        bool hasBaseStyles = false;
        foreach (var dict in appResources.MergedDictionaries)
        {
            var src = dict.Source?.OriginalString ?? string.Empty;
            if (src.EndsWith("AuraBaseStyles.xaml", StringComparison.OrdinalIgnoreCase))
            {
                hasBaseStyles = true;
                break;
            }
        }

        if (!hasBaseStyles)
        {
            appResources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/ZeroAura.UI.Shared;component/Themes/AuraBaseStyles.xaml", UriKind.Absolute)
            });
        }

        if (targetWindow != null)
        {
            AuraBackdropHelper.ApplyWindowBackdrop(targetWindow, isDark, backdropMode, reducedTransparency);
        }
    }
}
