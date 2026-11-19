using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using TimeQuest.App.Themes;
using TimeQuest.Core.Models;
using Windows.UI;

namespace TimeQuest.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language) =>
        (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        (value is Visibility.Visible) ^ Invert;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is null or "" ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

public sealed class NullToBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value is not (null or "");

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

public sealed class BoolToThicknessConverter : IValueConverter
{
    public double Thickness { get; set; } = 2;

    public object Convert(object value, Type targetType, object parameter, string language) => new Thickness(value is true ? Thickness : 0);

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

/// <summary>Lets x:Bind TwoWay bind object-typed properties (ComboBox.SelectedItem) to typed view-model properties.</summary>
public sealed class IdentityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => value;
}

public sealed class CategoryBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is Category c ? CategoryColors.Brush(c) : new SolidColorBrush(Colors.Gray);

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

public static class CategoryColors
{
    // Luna palettes: every color keeps >= 4.5:1 against the white block text; hue + lightness differ so they stay apart
    // for common color blindness. Dark variants are a little brighter so blocks stand out on charcoal.
    public static Color Color(Category c) => LunaTheme.IsDark
        ? c switch
        {
            Category.Game => Rgb(0xCC, 0x4A, 0x12),
            Category.Mechanics => Rgb(0x8F, 0x6B, 0x00),
            Category.Review => Rgb(0x2F, 0x6C, 0xC4),
            Category.Physical => Rgb(0x10, 0x84, 0x68),
            Category.Recovery => Rgb(0xA0, 0x4C, 0x9B),
            _ => Colors.Gray,
        }
        : c switch
        {
            Category.Game => Rgb(0xC2, 0x41, 0x0C),
            Category.Mechanics => Rgb(0x7C, 0x5B, 0x00),
            Category.Review => Rgb(0x1D, 0x5F, 0xB4),
            Category.Physical => Rgb(0x0E, 0x7A, 0x5F),
            Category.Recovery => Rgb(0x8E, 0x3E, 0x8A),
            _ => Colors.Gray,
        };

    public static SolidColorBrush Brush(Category c) => new(Color(c));

    public static string Glyph(Category c) => c switch
    {
        Category.Game => "",
        Category.Mechanics => "",
        Category.Review => "",
        Category.Physical => "",
        Category.Recovery => "",
        _ => "",
    };

    private static Color Rgb(byte r, byte g, byte b) => Windows.UI.Color.FromArgb(255, r, g, b);
}
