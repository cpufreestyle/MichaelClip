using System.Windows;
using MichaelClip.Sync;

namespace MichaelClip.Theme;

// MARK: - Theme, mirrors the color tokens on the Apple side
// The palette is deliberately close to the macOS build so the two look like
// the same product. Applied by swapping resource dictionaries at runtime.

public enum ThemeMode { System, Light, Dark }

public static class ThemeManager
{
    private const string Key = "themeMode";
    private static ThemeMode mode = ThemeMode.System;

    // macOS ThemeStore defaults to .system and persists the choice in
    // UserDefaults; store it in settings.json so a restart keeps it.
    public static ThemeMode Mode
    {
        get => mode;
        set
        {
            mode = value;
            SettingsStore.Set(Key, value.ToString());
        }
    }

    /// Reads the persisted choice. Call once at startup, before Apply().
    public static void Load()
    {
        var raw = SettingsStore.GetString(Key);
        if (Enum.TryParse<ThemeMode>(raw, true, out var stored))
        {
            mode = stored;
        }
    }

    public static void Apply(Window window)
    {
        var resolved = Mode switch
        {
            ThemeMode.Light => ThemeMode.Light,
            ThemeMode.Dark => ThemeMode.Dark,
            _ => SystemThemeIsDark() ? ThemeMode.Dark : ThemeMode.Light
        };

        var dict = new ResourceDictionary
        {
            Source = new Uri(
                resolved == ThemeMode.Dark
                    ? "pack://application:,,,/Theme/Dark.xaml"
                    : "pack://application:,,,/Theme/Light.xaml",
                UriKind.Absolute)
        };

        // The theme must live on Application.Resources, not only on the
        // window: the screens build their brushes in code via
        // Application.Current.Resources["..."], and a miss returns null,
        // which makes TextBlock.Foreground draw nothing at all (the search
        // bar and header icons were invisible for exactly this reason).
        // App.xaml's styles are direct entries, so clearing the merged
        // dictionaries does not drop them.
        var app = Application.Current;
        app.Resources.MergedDictionaries.Clear();
        app.Resources.MergedDictionaries.Add(dict);

        window.Resources.MergedDictionaries.Clear();
        window.Resources.MergedDictionaries.Add(dict);
    }

    private static bool SystemThemeIsDark()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int i && i == 0;
        }
        catch
        {
            return true; // default to dark, matching the other platforms
        }
    }
}
