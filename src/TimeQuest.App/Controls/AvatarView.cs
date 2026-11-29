using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using TimeQuest.App.Data;
using TimeQuest.App.Themes;
using Windows.Foundation;
using Windows.UI;

namespace TimeQuest.App.Controls;

/// <summary>
/// Avatar drawn with shapes: one of 6 base emblems, plus the equipped banner (behind), frame (ring) and badge (bottom
/// right) of <see cref="Card"/>, each drawn from its art spec (style + colors). Players with nothing equipped get the plain emblem.
/// </summary>
public sealed class AvatarView : Grid
{
    public static readonly DependencyProperty AvatarIdProperty =
        DependencyProperty.Register(nameof(AvatarId), typeof(int), typeof(AvatarView), new PropertyMetadata(1, Changed));
    public static readonly DependencyProperty CardProperty =
        DependencyProperty.Register(nameof(Card), typeof(PlayerCard), typeof(AvatarView), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty SizeProperty =
        DependencyProperty.Register(nameof(Size), typeof(double), typeof(AvatarView), new PropertyMetadata(64.0, Changed));
    public static readonly DependencyProperty ShowCosmeticsProperty =
        DependencyProperty.Register(nameof(ShowCosmetics), typeof(bool), typeof(AvatarView), new PropertyMetadata(true, Changed));

    /// <summary>Base emblem 1..6. When not set, the card's avatar_base is used.</summary>
    public int AvatarId { get => (int)GetValue(AvatarIdProperty); set => SetValue(AvatarIdProperty, value); }
    public PlayerCard? Card { get => (PlayerCard?)GetValue(CardProperty); set => SetValue(CardProperty, value); }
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
        var card = ShowCosmetics ? Card : null;
        var id = Math.Clamp(ReadLocalValue(AvatarIdProperty) == DependencyProperty.UnsetValue && Card is { } c ? c.AvatarBase : AvatarId, 1, 6);

        if (card?.Banner?.Art is { } banner) Children.Add(Banner(banner, s));

        var inset = s * 0.12;
        Children.Add(new Ellipse { Width = s - inset * 2, Height = s - inset * 2, Fill = new SolidColorBrush(Palette[id - 1]) });
        Children.Add(new Polygon { Points = Emblem(id, s), Fill = new SolidColorBrush(LunaTheme.Color("LunaAvatarEmblemColor")) });

        if (card?.Frame?.Art is { } frame) Children.Add(Frame(frame, s));
        if (card?.Badge?.Art is { } badge)
        {
            var b = s * 0.36;
            var box = Badge(badge, b);
            box.HorizontalAlignment = HorizontalAlignment.Right;
            box.VerticalAlignment = VerticalAlignment.Bottom;
            Children.Add(box);
        }
    }

    // ---------- Frames: a ring around the base circle, centered at radius 0.40 s ----------

    private static Canvas Frame(ItemArt art, double s)
    {
        var p = new ArtColors(art);
        var canvas = new Canvas { Width = s, Height = s };
        switch (art.Style)
        {
            case "double_ring":
                Ring(canvas, s, 0.425, 0.03, Grad(p.Light(0), p[1]));
                Ring(canvas, s, 0.375, 0.025, Grad(p[1], p[0]));
                break;
            case "dashed":
                Ring(canvas, s, 0.40, 0.015, new SolidColorBrush(p[1]));
                Ring(canvas, s, 0.40, 0.06, new SolidColorBrush(p[0]), [1.1, 0.7]);
                break;
            case "laurel":
                Ring(canvas, s, 0.385, 0.02, new SolidColorBrush(p[1]));
                foreach (var side in new[] { 1, -1 })
                    for (var k = 0; k < 7; k++)
                    {
                        var a = side * (28 + k * 21.0);
                        var (x, y) = Polar(s, 0.41, a);
                        double w = s * 0.13, h = s * 0.055;
                        var leaf = new Ellipse
                        {
                            Width = w, Height = h, Fill = Grad(p.Light(0), p[1]), Stroke = new SolidColorBrush(p[1]), StrokeThickness = Math.Max(0.5, s * 0.006),
                            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform { Angle = a + side * 28 },
                        };
                        Place(canvas, leaf, x - w / 2, y - h / 2);
                    }
                break;
            case "gem":
                Ring(canvas, s, 0.40, 0.05, Grad(p.Light(0), p[1]));
                foreach (var a in new[] { 0.0, 90, 180, 270 })
                {
                    var (x, y) = Polar(s, 0.40, a);
                    var g = s * 0.075;
                    canvas.Children.Add(new Polygon
                    {
                        Points = [new(x, y - g * 1.25), new(x + g, y), new(x, y + g * 1.25), new(x - g, y)],
                        Fill = Grad(p.Light(2), p[2], 135), Stroke = new SolidColorBrush(p.Dark(2)), StrokeThickness = Math.Max(1, s * 0.01),
                    });
                }
                break;
            case "flame":
                for (var i = 0; i < 12; i++)
                {
                    var a = i * 30.0;
                    var (x1, y1) = Polar(s, 0.39, a - 11);
                    var (x2, y2) = Polar(s, 0.39, a + 11);
                    var (tx, ty) = Polar(s, 0.495, a + 6);
                    var (mx, my) = Polar(s, 0.39, a);
                    canvas.Children.Add(new Polygon
                    {
                        Points = [new(x1, y1), new(tx, ty), new(x2, y2)],
                        Fill = new LinearGradientBrush
                        {
                            MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(mx, my), EndPoint = new Point(tx, ty),
                            GradientStops = { new() { Color = p[0], Offset = 0 }, new() { Color = p[2], Offset = 1 } },
                        },
                    });
                }
                Ring(canvas, s, 0.39, 0.05, Grad(p[0], p[1]));
                break;
            case "pixel":
                var cell = s / 14;
                for (var i = 0; i < 14; i++)
                    for (var j = 0; j < 14; j++)
                    {
                        double cx = (i + 0.5) * cell - s / 2, cy = (j + 0.5) * cell - s / 2;
                        var r = Math.Sqrt(cx * cx + cy * cy) / s;
                        if (r < 0.355 || r > 0.455) continue;
                        Place(canvas, new Rectangle { Width = cell, Height = cell, Fill = new SolidColorBrush((i + j) % 2 == 0 ? p[0] : p[1]) }, i * cell, j * cell);
                    }
                break;
            case "season":
                Ring(canvas, s, 0.40, 0.07, Grad(p.Light(0), p[1]));
                Ring(canvas, s, 0.36, 0.012, new SolidColorBrush(p.Light(1)));
                var (sx, sy) = Polar(s, 0.40, 0);
                var star = Star(s * 0.2, 0.5);
                canvas.Children.Add(new Polygon
                {
                    Points = Offset(star, sx - s * 0.1, sy - s * 0.1),
                    Fill = Grad(p.Light(2), p[2]), Stroke = new SolidColorBrush(p.Dark(1)), StrokeThickness = Math.Max(1, s * 0.01),
                });
                break;
            default: // ring
                Ring(canvas, s, 0.40, 0.065, Grad(p.Light(0), p[1]));
                Ring(canvas, s, 0.37, 0.01, new SolidColorBrush(p.Dark(1)));
                break;
        }
        return canvas;
    }

    private static void Ring(Canvas canvas, double s, double radius, double thickness, Brush stroke, double[]? dash = null)
    {
        var d = (radius * 2 + thickness) * s;
        var e = new Ellipse { Width = d, Height = d, Stroke = stroke, StrokeThickness = thickness * s };
        if (dash is not null) e.StrokeDashArray = [.. dash];
        Place(canvas, e, (s - d) / 2, (s - d) / 2);
    }

    // ---------- Banners: drawn behind the base circle, visible around its edge ----------

    private static Canvas Banner(ItemArt art, double s)
    {
        var p = new ArtColors(art);
        var canvas = new Canvas { Width = s, Height = s, Opacity = 0.95 };
        void Add(Brush fill, params (double X, double Y)[] pts) => canvas.Children.Add(new Polygon { Points = Pts(s, pts), Fill = fill });
        switch (art.Style)
        {
            case "ribbon":
                Add(new SolidColorBrush(p.Dark(1)), (0, 0.6), (0.12, 0.6), (0.12, 0.86), (0, 0.86), (0.07, 0.73));
                Add(new SolidColorBrush(p.Dark(1)), (1, 0.6), (0.88, 0.6), (0.88, 0.86), (1, 0.86), (0.93, 0.73));
                Add(Grad(p.Light(0), p[0]), (0.06, 0.56), (0.94, 0.56), (0.94, 0.8), (0.06, 0.8));
                break;
            case "flag":
                Add(Grad(p.Light(0), p[1], 45), (0.04, 0.03), (0.96, 0.03), (0.96, 0.82), (0.73, 0.73), (0.5, 0.82), (0.27, 0.73), (0.04, 0.82));
                Add(new SolidColorBrush(p.Dark(1)), (0, 0), (1, 0), (1, 0.06), (0, 0.06));
                break;
            case "chevron":
                Add(Grad(p.Light(0), p[0]), (0.08, 0), (0.92, 0), (0.92, 0.78), (0.5, 1), (0.08, 0.78));
                Add(new SolidColorBrush(p[1]), (0.08, 0.48), (0.5, 0.7), (0.92, 0.48), (0.92, 0.62), (0.5, 0.86), (0.08, 0.62));
                break;
            case "split":
                Add(new SolidColorBrush(p[0]), (0.04, 0.04), (0.96, 0.04), (0.04, 0.96));
                Add(new SolidColorBrush(p[1]), (0.96, 0.04), (0.96, 0.96), (0.04, 0.96));
                break;
            case "stripes":
                const int n = 5;
                for (var i = 0; i < n; i++)
                {
                    double x0 = 0.06 + i * 0.88 / n, x1 = x0 + 0.88 / n;
                    Add(new SolidColorBrush(p.Cycle(i)), (x0, 0), (x1, 0), (x1, i == n / 2 ? 0.86 : 0.94), (x0, i == n / 2 ? 0.86 : 0.94));
                }
                break;
            default: // pennant
                Add(Grad(p[0], p[1]), (0.18, 0), (0.82, 0), (0.82, 1), (0.5, 0.86), (0.18, 1));
                break;
        }
        return canvas;
    }

    // ---------- Badges: a small emblem in a b x b box ----------

    private static Canvas Badge(ItemArt art, double b)
    {
        var p = new ArtColors(art);
        var canvas = new Canvas { Width = b, Height = b };
        var stroke = new SolidColorBrush(p.Dark(1));
        var t = Math.Max(1, b * 0.05);
        var fill = Grad(p.Light(0), p[0]);
        void Add(Brush f, PointCollection pts, bool outline = true) =>
            canvas.Children.Add(new Polygon { Points = pts, Fill = f, Stroke = outline ? stroke : null, StrokeThickness = t, StrokeLineJoin = PenLineJoin.Round });
        switch (art.Style)
        {
            case "shield":
                Add(fill, Pts(b, (0.5, 0.04), (0.92, 0.18), (0.86, 0.6), (0.5, 0.96), (0.14, 0.6), (0.08, 0.18)));
                Add(new SolidColorBrush(p[1]), Pts(b, (0.5, 0.3), (0.72, 0.42), (0.72, 0.56), (0.5, 0.44), (0.28, 0.56), (0.28, 0.42)), false);
                break;
            case "bolt":
                Add(fill, Pts(b, (0.62, 0.02), (0.16, 0.58), (0.46, 0.58), (0.36, 0.98), (0.86, 0.4), (0.55, 0.4), (0.68, 0.02)));
                break;
            case "crown":
                Add(fill, Pts(b, (0.08, 0.78), (0.06, 0.28), (0.3, 0.5), (0.5, 0.16), (0.7, 0.5), (0.94, 0.28), (0.92, 0.78)));
                Add(new SolidColorBrush(p[1]), Pts(b, (0.08, 0.76), (0.92, 0.76), (0.92, 0.92), (0.08, 0.92)));
                foreach (var (x, y) in new[] { (0.06, 0.28), (0.5, 0.16), (0.94, 0.28) })
                    Place(canvas, new Ellipse { Width = b * 0.14, Height = b * 0.14, Fill = new SolidColorBrush(p[2]), Stroke = stroke, StrokeThickness = t * 0.6 }, (x - 0.07) * b, (y - 0.07) * b);
                break;
            case "medal":
                Add(new SolidColorBrush(p[1]), Pts(b, (0.24, 0), (0.44, 0), (0.56, 0.42), (0.36, 0.42)), false);
                Add(new SolidColorBrush(p.Dark(1)), Pts(b, (0.56, 0), (0.76, 0), (0.64, 0.42), (0.44, 0.42)), false);
                Place(canvas, new Ellipse { Width = b * 0.6, Height = b * 0.6, Fill = fill, Stroke = stroke, StrokeThickness = t }, b * 0.2, b * 0.38);
                Add(new SolidColorBrush(p.Light(2)), Offset(Star(b * 0.36, 0.45), b * 0.32, b * 0.5), false);
                break;
            case "diamond":
                Add(Grad(p.Light(0), p[0], 135), Pts(b, (0.16, 0.34), (0.36, 0.1), (0.64, 0.1), (0.84, 0.34), (0.5, 0.94)));
                canvas.Children.Add(new Polyline
                {
                    Points = Pts(b, (0.16, 0.34), (0.84, 0.34), (0.64, 0.1), (0.5, 0.34), (0.36, 0.1), (0.16, 0.34), (0.5, 0.94), (0.84, 0.34)),
                    Stroke = new SolidColorBrush(p.Light(1)), StrokeThickness = t * 0.6,
                });
                break;
            case "heart":
                var heart = new PointCollection();
                for (var i = 0; i < 48; i++)
                {
                    var a = i * Math.PI * 2 / 48;
                    var x = 16 * Math.Pow(Math.Sin(a), 3);
                    var y = -(13 * Math.Cos(a) - 5 * Math.Cos(2 * a) - 2 * Math.Cos(3 * a) - Math.Cos(4 * a));
                    heart.Add(new Point((0.5 + x / 36) * b, (0.5 + (y - 2.5) / 34) * b));
                }
                Add(fill, heart);
                break;
            case "trophy":
                foreach (var x in new[] { 0.04, 0.66 })
                    Place(canvas, new Ellipse { Width = b * 0.3, Height = b * 0.28, Stroke = stroke, StrokeThickness = t * 1.4 }, x * b, 0.14 * b);
                Add(fill, Pts(b, (0.22, 0.08), (0.78, 0.08), (0.74, 0.42), (0.6, 0.56), (0.4, 0.56), (0.26, 0.42)));
                Add(new SolidColorBrush(p[1]), Pts(b, (0.44, 0.55), (0.56, 0.55), (0.56, 0.74), (0.44, 0.74)), false);
                Add(new SolidColorBrush(p[1]), Pts(b, (0.26, 0.74), (0.74, 0.74), (0.74, 0.9), (0.26, 0.9)));
                break;
            default: // star
                Add(fill, Star(b, 0.48));
                break;
        }
        return canvas;
    }

    // ---------- Helpers ----------

    /// <summary>The art's colors with fallbacks: [1] defaults to a darker [0], [2] to a lighter [0].</summary>
    private sealed class ArtColors
    {
        private readonly List<Color> _colors;

        public ArtColors(ItemArt art)
        {
            _colors = (art.Colors ?? []).Select(Parse).OfType<Color>().ToList();
            if (_colors.Count == 0) _colors.Add(LunaTheme.Color("LunaAvatarFrameColor"));
            if (_colors.Count == 1) _colors.Add(Mix(_colors[0], Colors.Black, 0.35));
            if (_colors.Count == 2) _colors.Add(Mix(_colors[0], Colors.White, 0.45));
        }

        public Color this[int i] => _colors[Math.Min(i, _colors.Count - 1)];
        public Color Cycle(int i) => _colors[i % _colors.Count];
        public Color Light(int i) => Mix(this[i], Colors.White, 0.35);
        public Color Dark(int i) => Mix(this[i], Colors.Black, 0.3);
    }

    public static Color? Parse(string? hex)
    {
        var h = hex?.Trim().TrimStart('#') ?? "";
        if (h.Length is not (6 or 8) || !uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return null;
        if (h.Length == 6) v |= 0xFF000000;
        return Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(a.A,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static LinearGradientBrush Grad(Color top, Color bottom, double angle = 90) =>
        new(new GradientStopCollection { new() { Color = top, Offset = 0 }, new() { Color = bottom, Offset = 1 } }, angle);

    /// <summary>Point at radius r (fraction of s) and angle a (degrees clockwise from the top) around the center.</summary>
    private static (double X, double Y) Polar(double s, double r, double a)
    {
        var rad = a * Math.PI / 180;
        return (s / 2 + r * s * Math.Sin(rad), s / 2 - r * s * Math.Cos(rad));
    }

    private static void Place(Canvas canvas, UIElement e, double left, double top)
    {
        Canvas.SetLeft(e, left);
        Canvas.SetTop(e, top);
        canvas.Children.Add(e);
    }

    private static PointCollection Offset(PointCollection pts, double dx, double dy)
    {
        var moved = new PointCollection();
        foreach (var pt in pts) moved.Add(new Point(pt.X + dx, pt.Y + dy));
        return moved;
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
