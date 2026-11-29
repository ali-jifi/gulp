using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TimeQuest.App.Data;
using TimeQuest.App.Themes;
using TimeQuest.Core.Models;
using Windows.UI;

namespace TimeQuest.App.Controls;

/// <summary>Player summary: avatar with cosmetics, name, equipped title, level, season tier chip and team role chip.</summary>
public sealed class PlayerCardView : Grid
{
    public static readonly DependencyProperty CardProperty =
        DependencyProperty.Register(nameof(Card), typeof(PlayerCard), typeof(PlayerCardView), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty AvatarSizeProperty =
        DependencyProperty.Register(nameof(AvatarSize), typeof(double), typeof(PlayerCardView), new PropertyMetadata(40.0, Changed));
    public static readonly DependencyProperty ShowRoleProperty =
        DependencyProperty.Register(nameof(ShowRole), typeof(bool), typeof(PlayerCardView), new PropertyMetadata(true, Changed));

    public PlayerCard? Card { get => (PlayerCard?)GetValue(CardProperty); set => SetValue(CardProperty, value); }
    public double AvatarSize { get => (double)GetValue(AvatarSizeProperty); set => SetValue(AvatarSizeProperty, value); }
    public bool ShowRole { get => (bool)GetValue(ShowRoleProperty); set => SetValue(ShowRoleProperty, value); }
    // AvatarSize 0 hides the avatar (when a larger one is shown next to the card).

    public PlayerCardView()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Loaded += (_, _) => Build();
        ActualThemeChanged += (_, _) => Build();
    }

    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((PlayerCardView)d).Build();

    private void Build()
    {
        Children.Clear();
        if (Card is not { } card) return;
        ColumnSpacing = AvatarSize > 0 ? 8 : 0;
        if (AvatarSize > 0) Children.Add(new AvatarView { Card = card, Size = AvatarSize, VerticalAlignment = VerticalAlignment.Center });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        var name = new TextBlock { Text = card.DisplayName, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        ToolTipService.SetToolTip(name, card.DisplayName);
        text.Children.Add(name);
        if (card.Title?.Art is { } title && !string.IsNullOrWhiteSpace(title.Text)) text.Children.Add(new TitleView { Art = title, HorizontalAlignment = HorizontalAlignment.Left });

        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        chips.Children.Add(new TextBlock { Text = $"Lv {card.Level}", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = LunaTheme.Brush("LunaMutedTextBrush") });
        if (card.Tier is { } tier) chips.Children.Add(Chip(TierName(tier), new SolidColorBrush(TierColor(tier)), new SolidColorBrush(Colors.White), null));
        if (ShowRole && card.Role is { } role and not TeamRole.Member)
            chips.Children.Add(Chip(RoleName(role), LunaTheme.Brush("LunaSelectionLightBrush"), LunaTheme.Brush("LunaBlueTextBrush"), LunaTheme.Brush("LunaPanelBorderBrush")));
        text.Children.Add(chips);
        SetColumn(text, 1);
        Children.Add(text);
    }

    public static Border Chip(string label, Brush background, Brush foreground, Brush? border) => new()
    {
        Background = background, BorderBrush = border, BorderThickness = new Thickness(border is null ? 0 : 1), CornerRadius = new CornerRadius(7),
        Padding = new Thickness(6, 0, 6, 1), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = label, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = foreground, TextTrimming = TextTrimming.CharacterEllipsis },
    };

    public static string TierName(SeasonTier tier) => tier.ToString();

    public static string RoleName(TeamRole role) => role == TeamRole.Owner ? "Coach" : role.ToString();

    /// <summary>Tier chip colors (dark enough for white text on both themes).</summary>
    public static Color TierColor(SeasonTier tier) => tier switch
    {
        SeasonTier.Bronze => Color.FromArgb(255, 0x9A, 0x5B, 0x2C),
        SeasonTier.Silver => Color.FromArgb(255, 0x6E, 0x74, 0x7B),
        SeasonTier.Gold => Color.FromArgb(255, 0xA8, 0x83, 0x0A),
        SeasonTier.Platinum => Color.FromArgb(255, 0x2F, 0x7F, 0x8C),
        _ => Color.FromArgb(255, 0x2A, 0x6C, 0xC8),
    };
}

/// <summary>Equipped title text: plain (muted), gold (gradient) or glow (tinted pill), colored from the art spec.</summary>
public sealed class TitleView : Grid
{
    public static readonly DependencyProperty ArtProperty =
        DependencyProperty.Register(nameof(Art), typeof(ItemArt), typeof(TitleView), new PropertyMetadata(null, (d, _) => ((TitleView)d).Build()));

    public ItemArt? Art { get => (ItemArt?)GetValue(ArtProperty); set => SetValue(ArtProperty, value); }

    public TitleView()
    {
        Loaded += (_, _) => Build();
        ActualThemeChanged += (_, _) => Build();
    }

    private void Build()
    {
        Children.Clear();
        if (Art is not { } art || string.IsNullOrWhiteSpace(art.Text)) return;
        var pill = new Border();
        var color = art.Colors is { Count: > 0 } c && AvatarView.Parse(c[0]) is { } parsed ? parsed : LunaTheme.Color("LunaAvatarFrameColor");
        var text = new TextBlock { Text = art.Text, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        ToolTipService.SetToolTip(text, art.Text);
        switch (art.Style)
        {
            case "gold":
                text.FontWeight = FontWeights.Bold;
                text.Foreground = new LinearGradientBrush(new GradientStopCollection
                {
                    new() { Color = Shade(color, 0.25), Offset = 0 }, new() { Color = color, Offset = 0.5 }, new() { Color = Shade(color, -0.25), Offset = 1 },
                }, 90);
                break;
            case "glow":
                text.FontWeight = FontWeights.Bold;
                text.Foreground = new SolidColorBrush(LunaTheme.IsDark ? Shade(color, 0.35) : color);
                pill.Background = new SolidColorBrush(Color.FromArgb(LunaTheme.IsDark ? (byte)70 : (byte)45, color.R, color.G, color.B));
                pill.CornerRadius = new CornerRadius(3);
                pill.Padding = new Thickness(4, 0, 4, 1);
                break;
            default:
                text.FontStyle = Windows.UI.Text.FontStyle.Italic;
                text.Foreground = LunaTheme.Brush("LunaMutedTextBrush");
                break;
        }
        pill.Child = text;
        Children.Add(pill);
    }

    /// <summary>Positive = toward white, negative = toward black.</summary>
    private static Color Shade(Color c, double t)
    {
        var target = t > 0 ? 255 : 0;
        t = Math.Abs(t);
        return Color.FromArgb(c.A, (byte)(c.R + (target - c.R) * t), (byte)(c.G + (target - c.G) * t), (byte)(c.B + (target - c.B) * t));
    }
}
