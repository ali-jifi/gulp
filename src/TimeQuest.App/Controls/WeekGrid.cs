using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using TimeQuest.App.Converters;
using TimeQuest.App.Themes;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;
using Windows.UI;

namespace TimeQuest.App.Controls;

public sealed record BlockSlot(int Weekday, int StartMinute);

/// <summary>
/// Week calendar: 7 ISO-weekday columns x 24 hours, 15-minute snapping. Click an empty slot to create,
/// drag a block to move it, drag its bottom edge to resize (15..240 min). Assigned (coach-locked) blocks
/// and read-only mode disable move/resize.
/// </summary>
public sealed class WeekGrid : Grid
{
    public const int Snap = 15;
    private const double GutterWidth = 48;
    private const double HeaderHeight = 28;
    private const double ResizeZone = 8;
    private const double DragThreshold = 4;
    /// <summary>Narrower windows scroll horizontally instead of truncating titles to a few letters.</summary>
    public const double MinColumnWidth = 80;

    private readonly TranslateTransform _headerShift = new();
    private readonly Canvas _header = new() { Height = HeaderHeight };
    private readonly Canvas _canvas = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly ScrollViewer _scroll;
    private readonly Dictionary<Guid, CursorBorder> _blockViews = [];
    private IReadOnlyList<ScheduleBlock> _blocks = [];
    private HashSet<Guid> _warned = [];
    private DateOnly _weekStart = WeekMath.WeekStart(DateOnly.FromDateTime(DateTime.Today));
    private DateTimeOffset _nowLocal = DateTimeOffset.Now;

    private Drag? _drag;
    private Guid? _selectedId;

    public double HourHeight { get; set; } = 48;
    public bool IsReadOnly { get; set; }

    public event EventHandler<BlockSlot>? CreateRequested;
    public event EventHandler<ScheduleBlock>? BlockChanged;
    public event EventHandler<ScheduleBlock>? BlockClicked;

    private sealed record Drag(ScheduleBlock Block, CursorBorder View, bool Resize, double OffsetY, Windows.Foundation.Point Origin, uint PointerId)
    {
        public bool Moved { get; set; }
        public ScheduleBlock Preview { get; set; } = Block;
    }

    public WeekGrid()
    {
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderHeight) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Children.Add(_header);
        _scroll = new ScrollViewer
        {
            Content = _canvas,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        // The day header lives outside the scroller: keep it aligned with the horizontally scrolled canvas.
        _header.RenderTransform = _headerShift;
        _scroll.ViewChanged += (_, _) => _headerShift.X = -_scroll.HorizontalOffset;
        SetRow(_scroll, 1);
        Children.Add(_scroll);

        ActualThemeChanged += (_, _) => Render();
        SizeChanged += (_, e) =>
        {
            Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            Render();
        };
        _canvas.PointerPressed += Canvas_PointerPressed;
        _canvas.PointerMoved += Canvas_PointerMoved;
        _canvas.PointerReleased += Canvas_PointerReleased;
        _canvas.PointerCanceled += (_, _) => CancelDrag();
        _canvas.PointerCaptureLost += (_, _) => CancelDrag();
        Loaded += (_, _) => ScrollToNow();
    }

    /// <summary>Shows the current time (from two hours before) and today's column; other weeks open at 07:00.</summary>
    private void ScrollToNow()
    {
        var todayIndex = DateOnly.FromDateTime(_nowLocal.DateTime).DayNumber - _weekStart.DayNumber;
        var inWeek = todayIndex is >= 0 and < 7;
        var hour = inWeek ? Math.Max(0, _nowLocal.Hour - 2) : 7;
        double? x = inWeek ? Math.Max(0, (todayIndex - 1) * ColumnWidth) : null;
        _scroll.ChangeView(x, hour * HourHeight, null, true);
    }

    /// <param name="warned">Blocks to outline (overlaps).</param>
    public void SetData(IReadOnlyList<ScheduleBlock> blocks, DateOnly weekStart, DateTimeOffset nowLocal, IEnumerable<Guid> warned)
    {
        _blocks = blocks.Where(b => b.Active).ToList();
        _weekStart = weekStart;
        _nowLocal = nowLocal;
        _warned = [.. warned];
        Render();
    }

    private double ColumnWidth => Math.Max(MinColumnWidth, Math.Floor((ActualWidth - GutterWidth) / 7));
    private double MinuteHeight => HourHeight / 60;

    private void Render()
    {
        if (ActualWidth <= 0) return;
        var colW = ColumnWidth;
        var totalH = HourHeight * 24;
        _canvas.Width = GutterWidth + colW * 7;
        _canvas.Height = totalH;
        _canvas.Children.Clear();
        _header.Children.Clear();
        _header.Background = Theme("LunaHeaderRowBrush");
        _canvas.Background = Theme("LunaPanelBrush");
        _blockViews.Clear();

        var line = Theme("LunaGridLineBrush");
        var halfLine = Theme("LunaGridLineLightBrush");
        var muted = Theme("LunaMutedTextBrush");
        var headerLine = Theme("LunaHeaderRowSeparatorBrush");
        var onAccent = Theme("LunaOnAccentTextBrush");
        var today = DateOnly.FromDateTime(_nowLocal.DateTime);

        var gutter = new Rectangle { Width = GutterWidth, Height = totalH, Fill = Theme("LunaPanelAltBrush"), IsHitTestVisible = false };
        _canvas.Children.Add(gutter);

        for (var d = 0; d < 7; d++)
        {
            var date = _weekStart.AddDays(d);
            var x = GutterWidth + d * colW;
            var isToday = date == today;
            var label = new TextBlock
            {
                Text = $"{date:ddd} {date.Day}",
                Foreground = onAccent,
                FontWeight = FontWeights.Bold,
                FontSize = 11,
                Width = colW,
                TextAlignment = TextAlignment.Center,
            };
            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, (HeaderHeight - 16) / 2);
            _header.Children.Add(label);
            var headerSep = new Rectangle { Width = 1, Height = HeaderHeight - 8, Fill = headerLine };
            Canvas.SetLeft(headerSep, x);
            Canvas.SetTop(headerSep, 4);
            _header.Children.Add(headerSep);

            if (isToday)
            {
                // XP "hot tab": orange strip under today's header, light blue column.
                var hot = new Rectangle { Width = colW, Height = 3, Fill = Theme("LunaHotBrush") };
                Canvas.SetLeft(hot, x);
                Canvas.SetTop(hot, HeaderHeight - 3);
                _header.Children.Add(hot);
                var tint = new Rectangle { Width = colW, Height = totalH, Fill = Theme("LunaTodayTintBrush"), IsHitTestVisible = false };
                Canvas.SetLeft(tint, x);
                _canvas.Children.Add(tint);
            }
            var sep = new Rectangle { Width = 1, Height = totalH, Fill = line, IsHitTestVisible = false };
            Canvas.SetLeft(sep, x);
            _canvas.Children.Add(sep);
        }

        for (var h = 0; h < 24; h++)
        {
            var y = h * HourHeight;
            var half = new Rectangle { Width = colW * 7, Height = 1, Fill = halfLine, IsHitTestVisible = false };
            Canvas.SetLeft(half, GutterWidth);
            Canvas.SetTop(half, y + HourHeight / 2);
            _canvas.Children.Add(half);
            var hl = new Rectangle { Width = GutterWidth + colW * 7, Height = 1, Fill = line, IsHitTestVisible = false };
            Canvas.SetTop(hl, y);
            _canvas.Children.Add(hl);
            var t = new TextBlock { Text = $"{h:00}:00", Foreground = muted, FontSize = 11, IsHitTestVisible = false };
            Canvas.SetLeft(t, 8);
            Canvas.SetTop(t, y + 2);
            _canvas.Children.Add(t);
        }

        foreach (var b in _blocks) _canvas.Children.Add(CreateBlockView(b));

        var todayIndex = today.DayNumber - _weekStart.DayNumber;
        if (todayIndex is >= 0 and < 7)
        {
            var minutes = _nowLocal.Hour * 60 + _nowLocal.Minute;
            var now = new Rectangle { Width = colW, Height = 2, Fill = Theme("LunaNowLineBrush"), IsHitTestVisible = false };
            Canvas.SetLeft(now, GutterWidth + todayIndex * colW);
            Canvas.SetTop(now, minutes * MinuteHeight);
            _canvas.Children.Add(now);
        }
    }

    private const double TitleLine = 14;
    private const double TimeLine = 13;

    /// <summary>Picks a layout that fits the block's pixel height so text is never cut off mid-line.</summary>
    private static UIElement BuildBlockContent(ScheduleBlock b, double available)
    {
        var titleLines = available >= TitleLine * 2 + TimeLine ? 2 : available >= TitleLine ? 1 : 0;
        if (titleLines == 0) return new Grid();
        var showTimeRow = available >= TitleLine * titleLines + TimeLine;

        var white = new SolidColorBrush(Colors.White);
        var dim = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255));
        var title = new TextBlock
        {
            Text = b.Title, FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = white,
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = titleLines == 2 ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MaxLines = titleLines, LineHeight = TitleLine, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        var top = new Grid
        {
            ColumnDefinitions = { new() { Width = GridLength.Auto }, new() { Width = new GridLength(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } },
        };
        if (b.IsAssigned) top.Children.Add(new FontIcon { Glyph = "", FontSize = 11, Foreground = white, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 4, 0) });
        SetColumn(title, 1);
        top.Children.Add(title);
        if (!showTimeRow)
        {
            // One-line blocks show the start time beside the title instead of on a row that wouldn't fit.
            var start = new TextBlock { Text = $"{b.StartTime:HH\\:mm}", FontSize = 11, Margin = new Thickness(4, 0, 0, 0), Foreground = dim, LineHeight = TitleLine, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            SetColumn(start, 2);
            top.Children.Add(start);
            return top;
        }
        var time = new TextBlock
        {
            Text = $"{b.StartTime:HH\\:mm}-{b.StartTime.AddMinutes(b.DurationMin):HH\\:mm}", FontSize = 11, Foreground = dim,
            TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = TimeLine, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        return new StackPanel { Children = { top, time } };
    }

    private CursorBorder CreateBlockView(ScheduleBlock b)
    {
        var locked = b.IsAssigned;
        var color = CategoryColors.Color(b.Category);
        var view = new CursorBorder
        {
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new() { Color = Blend(color, Colors.White, 0.22), Offset = 0 },
                new() { Color = color, Offset = 0.35 },
                new() { Color = Blend(color, Colors.Black, 0.12), Offset = 1 },
            }, 90),
            BorderBrush = _warned.Contains(b.Id) ? Theme("LunaHotBrush") : new SolidColorBrush(Blend(color, Colors.Black, 0.35)),
            BorderThickness = new Thickness(_warned.Contains(b.Id) ? 2 : 1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(6, 2, 6, 2),
            Children = { new Grid() },
            Tag = b,
            Opacity = locked ? 0.9 : 1,
        };
        if (b.Id == _selectedId)
        {
            // Classic dotted focus rectangle on the last block the user picked.
            view.Children.Add(new Rectangle
            {
                Stroke = Theme("LunaFocusRectBrush"),
                StrokeThickness = 1,
                StrokeDashArray = [1, 1],
                Margin = new Thickness(-4, 0, -4, 0),
                IsHitTestVisible = false,
            });
        }
        ToolTipService.SetToolTip(view, $"{b.Title} ({b.Category}, {b.DurationMin} min){(locked ? "\nAssigned by your coach" : "")}");
        Place(view, b);
        _blockViews[b.Id] = view;
        if (!locked && !IsReadOnly)
            view.PointerMoved += (_, e) =>
            {
                if (_drag is null) view.SetCursor(e.GetCurrentPoint(view).Position.Y >= view.ActualHeight - ResizeZone ? InputSystemCursorShape.SizeNorthSouth : InputSystemCursorShape.SizeAll);
            };
        return view;
    }

    private void Place(CursorBorder view, ScheduleBlock b)
    {
        var colW = ColumnWidth;
        view.Width = colW - 8;
        view.Height = Math.Max(12, b.DurationMin * MinuteHeight - 2);
        Canvas.SetLeft(view, GutterWidth + (b.Weekday - 1) * colW + 4);
        Canvas.SetTop(view, b.StartMinute() * MinuteHeight + 1);
        // Index 0 is the text; the focus rectangle (if any) stays on top. Rebuilt so drag-resizing never clips.
        var chrome = view.Padding.Top + view.Padding.Bottom + 2 * view.BorderThickness.Top;
        view.Children[0] = BuildBlockContent(b, view.Height - chrome);
    }

    private void Canvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(_canvas);
        if (!pt.Properties.IsLeftButtonPressed) return;
        var view = FindBlockView(e.OriginalSource as DependencyObject);
        if (view?.Tag is ScheduleBlock block)
        {
            var local = e.GetCurrentPoint(view).Position;
            var resize = local.Y >= view.ActualHeight - ResizeZone;
            _selectedId = block.Id;
            _drag = new Drag(block, view, resize, local.Y, pt.Position, e.Pointer.PointerId);
            _canvas.CapturePointer(e.Pointer);
            e.Handled = true;
            return;
        }

        if (IsReadOnly || pt.Position.X < GutterWidth) return;
        var weekday = Math.Clamp((int)((pt.Position.X - GutterWidth) / ColumnWidth) + 1, 1, 7);
        var minute = Math.Clamp(SnapMinutes(pt.Position.Y / MinuteHeight, floor: true), 0, 24 * 60 - Snap);
        CreateRequested?.Invoke(this, new BlockSlot(weekday, minute));
        e.Handled = true;
    }

    private void Canvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is null || e.Pointer.PointerId != _drag.PointerId) return;
        var p = e.GetCurrentPoint(_canvas).Position;
        if (!_drag.Moved && Math.Abs(p.X - _drag.Origin.X) < DragThreshold && Math.Abs(p.Y - _drag.Origin.Y) < DragThreshold) return;
        if (_drag.Block.IsAssigned || IsReadOnly) return;
        _drag.Moved = true;

        var b = _drag.Block;
        ScheduleBlock preview;
        if (_drag.Resize)
        {
            var end = SnapMinutes(p.Y / MinuteHeight, floor: false);
            var duration = Math.Clamp(end - b.StartMinute(), Defaults.MinBlockDurationMin, Defaults.MaxBlockDurationMin);
            duration = Math.Min(duration, 24 * 60 - b.StartMinute());
            preview = b with { DurationMin = duration };
        }
        else
        {
            var weekday = Math.Clamp((int)((p.X - GutterWidth) / ColumnWidth) + 1, 1, 7);
            var start = Math.Clamp(SnapMinutes((p.Y - _drag.OffsetY) / MinuteHeight, floor: false), 0, 24 * 60 - b.DurationMin);
            preview = b with { Weekday = weekday, StartTime = new TimeOnly(start / 60, start % 60) };
        }
        _drag.Preview = preview;
        var overlaps = ScheduleValidator.OverlapsWith(preview, _blocks).Count > 0;
        _drag.View.BorderBrush = Theme(overlaps ? "LunaHotBrush" : "LunaButtonBorderBrush");
        _drag.View.BorderThickness = new Thickness(2);
        Place(_drag.View, preview);
        e.Handled = true;
    }

    private void Canvas_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        var drag = _drag;
        _drag = null;
        _canvas.ReleasePointerCaptures();
        if (drag is null) return;
        e.Handled = true;
        if (!drag.Moved)
        {
            BlockClicked?.Invoke(this, drag.Block);
            return;
        }
        if (drag.Preview != drag.Block) BlockChanged?.Invoke(this, drag.Preview);
        else Render();
    }

    private void CancelDrag()
    {
        if (_drag is null) return;
        _drag = null;
        Render();
    }

    private static Brush Theme(string key) => LunaTheme.Brush(key);

    private static Color Blend(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static int SnapMinutes(double minutes, bool floor) =>
        (floor ? (int)Math.Floor(minutes / Snap) : (int)Math.Round(minutes / Snap)) * Snap;

    private static CursorBorder? FindBlockView(DependencyObject? d)
    {
        while (d is not null and not Canvas)
        {
            if (d is CursorBorder { Tag: ScheduleBlock } b) return b;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    /// <summary>Block view that exposes the protected cursor (move vs resize affordance).</summary>
    private sealed class CursorBorder : Grid
    {
        public void SetCursor(InputSystemCursorShape shape) => ProtectedCursor = InputSystemCursor.Create(shape);
    }
}
