using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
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
    public static Color Color(Category c) => c switch
    {
        Category.Game => Rgb(0xD0, 0x4A, 0x30),
        Category.Mechanics => Rgb(0xC9, 0x7B, 0x2E),
        Category.Review => Rgb(0x4F, 0x76, 0xA8),
        Category.Physical => Rgb(0x3F, 0x8F, 0x5C),
        Category.Recovery => Rgb(0x9C, 0x5E, 0x9A),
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
