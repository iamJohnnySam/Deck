using System.Windows;
using System.Windows.Media;
using Deck.Core.Settings;
using Microsoft.Win32;

namespace Deck.App.Themes;

/// <summary>Applies the chosen theme and accent to every Deck window, at once and without a restart.</summary>
public sealed class ThemeService : IDisposable
{
    private readonly Application application;
    private readonly LiveSettings<AppearanceSettings> appearance;
    private bool? appliedDark;

    public ThemeService(Application application, LiveSettings<AppearanceSettings> appearance)
    {
        (this.application, this.appearance) = (application, appearance);
        appearance.Changed += Apply;
        SystemEvents.UserPreferenceChanged += OnWindowsChanged;
        Apply();
    }

    public bool IsDark => appearance.Current.Theme switch
    {
        ThemeChoice.Light => false,
        ThemeChoice.Dark => true,
        _ => WindowsUsesDark(),
    };

    public event Action? Applied;

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnWindowsChanged;

    private void OnWindowsChanged(object sender, UserPreferenceChangedEventArgs e) => application.Dispatcher.BeginInvoke(Apply);

    private void Apply()
    {
        var dark = IsDark;
        var resources = application.Resources;
        if (dark != appliedDark)
        {
            var name = dark ? "Dark" : "Light";
            string[] sources =
            [
                $"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{name}.xaml",
                $"pack://application:,,,/Deck;component/Themes/{name}.xaml",
                "pack://application:,,,/Deck;component/Themes/Controls.xaml",
            ];
            for (var i = 0; i < sources.Length; i++)
            {
                var dictionary = new ResourceDictionary { Source = new Uri(sources[i]) };
                if (i < resources.MergedDictionaries.Count)
                    resources.MergedDictionaries[i] = dictionary;
                else
                    resources.MergedDictionaries.Add(dictionary);
            }

            appliedDark = dark;
        }

        var palette = AccentPalette.Derive(appearance.Current.Accent, dark);
        Set("Accent", palette.Accent);
        Set("AccentSoft", palette.Soft);
        Set("AccentInk", palette.Ink);

        // The names the built-in Windows control styles use.
        Set("AccentFillColorDefaultBrush", palette.Accent);
        Set("AccentFillColorSecondaryBrush", palette.Hover);
        Set("AccentFillColorTertiaryBrush", palette.Hover);
        Set("AccentTextFillColorPrimaryBrush", palette.Ink);
        Set("TextOnAccentFillColorPrimaryBrush", palette.OnAccent);
        Set("TextOnAccentFillColorSecondaryBrush", palette.OnAccent);

        double icon = appearance.Current.IconSize;
        resources["StripIconSize"] = icon;
        resources["StripGlyphSize"] = Math.Round(icon * 0.83);
        resources["StripButtonSize"] = icon + 16;

        Applied?.Invoke();

        void Set(string key, Rgb c)
        {
            var brush = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            brush.Freeze();
            resources[key] = brush;
        }
    }

    private static bool WindowsUsesDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
}
