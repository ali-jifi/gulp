using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace TimeQuest.App.Themes;

/// <summary>
/// Light (Luna) / Dark (Royale Noir-style) switch. The theme is applied by setting RequestedTheme on the window's root
/// element, so XAML using {ThemeResource Luna...} updates by itself. Code that builds visuals should read colors through
/// <see cref="Brush"/>/<see cref="Color"/> (not Application.Current.Resources, which always answers for the app theme)
/// and redraw on FrameworkElement.ActualThemeChanged.
/// </summary>
public static class LunaTheme
{
    private static FrameworkElement? _root;

    public static bool IsDark { get; private set; }

    /// <summary>Raised after the theme switched (title bar, popups and code-drawn visuals refresh on this).</summary>
    public static event EventHandler? Changed;

    public static ElementTheme ElementTheme => IsDark ? ElementTheme.Dark : ElementTheme.Light;

    public static void Attach(FrameworkElement root, bool dark)
    {
        _root = root;
        Apply(dark);
    }

    public static void Apply(bool dark)
    {
        IsDark = dark;
        if (_root is not null) _root.RequestedTheme = ElementTheme;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Looks a key up in the Light or Dark theme dictionary of Themes/Luna.xaml.</summary>
    public static object Resource(string key)
    {
        var theme = IsDark ? "Dark" : "Light";
        foreach (var dictionary in Application.Current.Resources.MergedDictionaries)
            if (dictionary.ThemeDictionaries.TryGetValue(theme, out var t) && t is ResourceDictionary rd && rd.TryGetValue(key, out var value))
                return value;
        return Application.Current.Resources[key];
    }

    public static Brush Brush(string key) => (Brush)Resource(key);

    public static Color Color(string key) => (Color)Resource(key);
}
