using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using TimeQuest.App.Themes;
using Windows.Foundation;
using Windows.UI;

namespace TimeQuest.App.Controls;

/// <summary>
/// Placeholder avatar drawn with shapes: one of 6 base emblems, plus the level cosmetics
/// (frame at level 2, banner at 4, badge at 6).
/// </summary>
public sealed class AvatarView : Grid
{
    public static readonly DependencyProperty AvatarIdProperty =
        DependencyProperty.Register(nameof(AvatarId), typeof(int), typeof(AvatarView), new PropertyMetadata(1, Changed));
    public static readonly DependencyProperty LevelProperty =
        DependencyProperty.Register(nameof(Level), typeof(int), typeof(AvatarView), new PropertyMetadata(1, Changed));
    public static readonly DependencyProperty SizeProperty =
        DependencyProperty.Register(nameof(Size), typeof(double), typeof(AvatarView), new PropertyMetadata(64.0, Changed));
    public static readonly DependencyProperty ShowCosmeticsProperty =
        DependencyProperty.Register(nameof(ShowCosmetics), typeof(bool), typeof(AvatarView), new PropertyMetadata(true, Changed));

    public int AvatarId { get => (int)GetValue(AvatarIdProperty); set => SetValue(AvatarIdProperty, value); }
    public int Level { get => (int)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public bool ShowCosmetics { get => (bool)GetValue(ShowCosmeticsProperty); set => SetValue(ShowCosmeticsProperty, value); }

    private static readonly Color[] Palette =
    [
        Color.FromArgb(255, 0xD0, 0x4A, 0x30), Color.FromArgb(255, 0x4F, 0x76, 0xA8), Color.FromArgb(255, 0x3F, 0x8F, 0x5C),
        Color.FromArgb(255, 0xC9, 0x7B, 0x2E), Color.FromArgb(255, 0x9C, 0x5E, 0x9A), Color.FromArgb(255, 0x6B, 0x6B, 0x6B),
    ];

    public AvatarView()
    {
        Loaded += (_, _) => Build();
        ActualThemeChanged += (_, _) => Build();
    }

    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((AvatarView)d).Build();

    private void Build()
    {
        Children.Clear();
        var s = Size;
        Width = s;
        Height = s;
        var id = Math.Clamp(AvatarId, 1, 6);
        var cosmetics = ShowCosmetics;
        var emblem = LunaTheme.Color("LunaAvatarEmblemColor");
        var frame = LunaTheme.Color("LunaAvatarFrameColor");
        var accent = LunaTheme.Color("LunaAvatarAccentColor");

        if (cosmetics && Level >= 4)
        {
            // Banner: pennant behind the emblem.
            Children.Add(new Polygon
            {
                Points = Pts(s, (0.18, 0), (0.82, 0), (0.82, 1), (0.5, 0.86), (0.18, 1)),
                Fill = new LinearGradientBrush(new GradientStopCollection { new() { Color = accent, Offset = 0 }, new() { Color = frame, Offset = 1 } }, 90),
                Opacity = 0.55,
            });
        }

        var inset = s * 0.12;
        Children.Add(new Ellipse { Width = s - inset * 2, Height = s - inset * 2, Fill = new SolidColorBrush(Palette[id - 1]) });
        Children.Add(new Polygon { Points = Emblem(id, s), Fill = new SolidColorBrush(emblem) });

        if (cosmetics && Level >= 2)
            Children.Add(new Ellipse { Width = s - inset * 1.4, Height = s - inset * 1.4, Stroke = new SolidColorBrush(frame), StrokeThickness = Math.Max(2, s * 0.05) });

        if (cosmetics && Level >= 6)
        {
            var b = s * 0.32;
            var badge = new Grid { Width = b, Height = b, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            badge.Children.Add(new Ellipse { Fill = new SolidColorBrush(accent), Stroke = new SolidColorBrush(emblem), StrokeThickness = Math.Max(1, b * 0.08) });
            badge.Children.Add(new Polygon { Points = Star(b, 0.3), Fill = new SolidColorBrush(emblem) });
            Children.Add(badge);
        }
    }

    private static PointCollection Emblem(int id, double s) => id switch
    {
        1 => Pts(s, (0.55, 0.25), (0.36, 0.53), (0.5, 0.53), (0.44, 0.75), (0.64, 0.45), (0.5, 0.45)), // bolt
        2 => Pts(s, (0.34, 0.34), (0.66, 0.34), (0.66, 0.66), (0.34, 0.66)), // square
        3 => Pts(s, (0.5, 0.28), (0.7, 0.36), (0.66, 0.6), (0.5, 0.74), (0.34, 0.6), (0.3, 0.36)), // shield
        4 => Pts(s, (0.5, 0.27), (0.73, 0.5), (0.5, 0.73), (0.27, 0.5)), // diamond
        5 => Star(s, 0.24), // star
        _ => Pts(s, (0.5, 0.28), (0.69, 0.39), (0.69, 0.61), (0.5, 0.72), (0.31, 0.61), (0.31, 0.39)), // hexagon
    };

    private static PointCollection Star(double s, double r)
    {
        var pts = new PointCollection();
        for (var i = 0; i < 10; i++)
        {
            var radius = (i % 2 == 0 ? r : r * 0.45) * s;
            var a = -Math.PI / 2 + i * Math.PI / 5;
            pts.Add(new Point(s / 2 + radius * Math.Cos(a), s / 2 + radius * Math.Sin(a)));
        }
        return pts;
    }

    private static PointCollection Pts(double s, params (double X, double Y)[] p)
    {
        var pts = new PointCollection();
        foreach (var (x, y) in p) pts.Add(new Point(x * s, y * s));
        return pts;
    }
}
