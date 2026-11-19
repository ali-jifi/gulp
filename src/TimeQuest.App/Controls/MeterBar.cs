using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TimeQuest.App.Converters;
using TimeQuest.App.Themes;
using TimeQuest.Core.Models;

namespace TimeQuest.App.Controls;

/// <summary>
/// Horizontal bar for review stats: a sunken track with a fill for <see cref="Value"/> (0..1). The fill is <see cref="Fill"/>
/// (set it with a ThemeResource), or the category color when <see cref="Category"/> is set (redrawn on theme change).
/// </summary>
public sealed class MeterBar : Grid
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(MeterBar),
        new PropertyMetadata(0.0, (d, _) => ((MeterBar)d).Update()));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(MeterBar),
        new PropertyMetadata(null, (d, _) => ((MeterBar)d).Update()));
    public static readonly DependencyProperty CategoryProperty = DependencyProperty.Register(nameof(Category), typeof(string), typeof(MeterBar),
        new PropertyMetadata(null, (d, _) => ((MeterBar)d).Update()));

    private readonly Border _track = new() { BorderThickness = new Thickness(1) };
    private readonly Border _fill = new() { Margin = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left };

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    /// <summary>block_category value ("Game", ...), or null to use <see cref="Fill"/>.</summary>
    public string? Category { get => (string?)GetValue(CategoryProperty); set => SetValue(CategoryProperty, value); }

    public MeterBar()
    {
        Height = 12;
        Children.Add(_track);
        Children.Add(_fill);
        SizeChanged += (_, _) => Update();
        ActualThemeChanged += (_, _) => Update();
    }

    private void Update()
    {
        _track.Background = LunaTheme.Brush("LunaPanelAltBrush");
        _track.BorderBrush = LunaTheme.Brush("LunaPanelBorderBrush");
        _fill.Background = Category is { } c && DbEnum.TryParse<Category>(c, out var cat) ? CategoryColors.Brush(cat)
            : Fill ?? LunaTheme.Brush("LunaXpGreenBrush");
        _fill.Width = Math.Max(0, (ActualWidth - 2) * Math.Clamp(Value, 0, 1));
    }
}
