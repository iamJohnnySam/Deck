using System.Windows;
using System.Windows.Media;
using Deck.Core.Motion;
using Deck.Core.Settings;
using Microsoft.Win32;

namespace Deck.App.Themes;

/// <summary>Applies the chosen theme and accent to every Deck window, at once and without a restart.</summary>
public sealed class ThemeService : IDisposable
{
    private readonly Application application;
    private readonly LiveSettings<AppearanceSettings> appearance;
    private readonly Wallpaper? wallpaper;
    private (bool Dark, Rgb Accent)? applied;

    public ThemeService(Application application, LiveSettings<AppearanceSettings> appearance, Wallpaper? wallpaper = null)
    {
        (this.application, this.appearance, this.wallpaper) = (application, appearance, wallpaper);
        appearance.Changed += Apply;
        if (wallpaper is not null)
            wallpaper.Changed += Apply;
        SystemEvents.UserPreferenceChanged += OnWindowsChanged;
        Apply();
    }

    public bool IsDark => appearance.Current.Theme switch
    {
        ThemeChoice.Light => false,
        ThemeChoice.Dark => true,
        _ => WindowsUsesDark(),
    };

    /// <summary>The chosen theme, with the picture's own colours when it follows the wallpaper.</summary>
    public ColourTheme Theme => Resolve(ColourTheme.Find(appearance.Current.ColourTheme));

    /// <summary>The accent in use. The wallpaper theme brings its own until the user picks one.</summary>
    public string Accent => Theme.Id == ColourTheme.WallpaperId && appearance.Current.Accent == ColourTheme.Find(ColourTheme.WallpaperId).Accent
        ? Theme.Accent : appearance.Current.Accent;

    public event Action? Applied;

    public ColourTheme Resolve(ColourTheme theme) => theme.Id == ColourTheme.WallpaperId ? wallpaper?.Theme ?? theme : theme;

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnWindowsChanged;

    private void OnWindowsChanged(object sender, UserPreferenceChangedEventArgs e) => application.Dispatcher.BeginInvoke(Apply);

    private void Apply()
    {
        var dark = IsDark;
        var resources = application.Resources;
        var theme = Theme;
        var look = appearance.Current;
        Mover.Choice = new(look.Feel, look.Speed, look.Animate && SystemParameters.ClientAreaAnimation);
        var colours = ThemeColours.Derive(theme, dark);
        var palette = AccentPalette.Derive(Accent, dark, colours.Sunken);

        // Built-in styles take the accent from these colours, and only when they load.
        foreach (var key in new[] { SystemColors.AccentColorKey, SystemColors.AccentColorLight1Key, SystemColors.AccentColorLight2Key, SystemColors.AccentColorDark1Key })
            resources[key] = ToColor(palette.Accent);
        foreach (var key in new[] { SystemColors.AccentColorLight3Key, SystemColors.AccentColorDark2Key, SystemColors.AccentColorDark3Key })
            resources[key] = ToColor(palette.Ink);

        if ((dark, palette.Accent) != applied)
        {
            var name = dark ? "Dark" : "Light";
            string[] sources =
            [
                $"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{name}.xaml",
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

            applied = (dark, palette.Accent);
            foreach (Window window in application.Windows)
                ListAccess.Refresh(window);
        }

        resources["StripTheme"] = theme;
        Set("Bg", colours.Bg);
        Set("Panel", colours.Panel);
        Set("Sunken", colours.Sunken);
        Set("Ink", colours.Ink);
        Set("Muted", colours.Muted);
        Set("Line", colours.Line);
        Set("Danger", colours.Danger);
        Set("StripAccent", colours.StripAccent);
        Set("StripInk", new(255, 255, 255));
        Set("StripLine", new(255, 255, 255), 0.28);
        Set("StripRest", colours.StripOverlay, colours.RestStrength);
        Set("StripHover", colours.StripOverlay, colours.HoverStrength);
        Set("StripActive", colours.StripOverlay, colours.ActiveStrength);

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
        resources["StripReadingSize"] = Math.Round(icon * 0.56);
        resources["StripSignSize"] = Math.Round(icon * 0.43);
        resources["StripReadingWidth"] = icon + 12;

        Applied?.Invoke();

        void Set(string key, Rgb c, double strength = 1)
        {
            var brush = new SolidColorBrush(ToColor(c, strength));
            brush.Freeze();
            resources[key] = brush;
        }
    }

    private static Color ToColor(Rgb c, double strength = 1) => Color.FromArgb((byte)Math.Round(255 * strength), c.R, c.G, c.B);

    private static bool WindowsUsesDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
}
