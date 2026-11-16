using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using TimeQuest.App.Converters;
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
    private const double GutterWidth = 56;
    private const double HeaderHeight = 40;
    private const double ResizeZone = 8;
    private const double DragThreshold = 4;

    private readonly Canvas _header = new() { Height = HeaderHeight };
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Colors.Transparent) };
    private readonly ScrollViewer _scroll;
    private readonly Dictionary<Guid, CursorBorder> _blockViews = [];
    private IReadOnlyList<ScheduleBlock> _blocks = [];
    private HashSet<Guid> _warned = [];
    private DateOnly _weekStart = WeekMath.WeekStart(DateOnly.FromDateTime(DateTime.Today));
    private DateTimeOffset _nowLocal = DateTimeOffset.Now;

    private Drag? _drag;

    public double HourHeight { get; set; } = 44;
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
        _scroll = new ScrollViewer { Content = _canvas, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled };
        SetRow(_scroll, 1);
        Children.Add(_scroll);

        SizeChanged += (_, _) => Render();
        _canvas.PointerPressed += Canvas_PointerPressed;
        _canvas.PointerMoved += Canvas_PointerMoved;
        _canvas.PointerReleased += Canvas_PointerReleased;
        _canvas.PointerCanceled += (_, _) => CancelDrag();
        _canvas.PointerCaptureLost += (_, _) => CancelDrag();
        Loaded += (_, _) => _scroll.ChangeView(null, Math.Max(0, 7 * HourHeight), null, true);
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

    private double ColumnWidth => Math.Max(60, (ActualWidth - GutterWidth - 16) / 7);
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
        _blockViews.Clear();

        var line = new SolidColorBrush(Color.FromArgb(255, 0x2A, 0x2A, 0x2A));
        var muted = new SolidColorBrush(Color.FromArgb(255, 0xA8, 0xA3, 0x9C));
        var cream = new SolidColorBrush(Color.FromArgb(255, 0xF1, 0xEE, 0xE9));
        var today = DateOnly.FromDateTime(_nowLocal.DateTime);

        for (var d = 0; d < 7; d++)
        {
            var date = _weekStart.AddDays(d);
            var x = GutterWidth + d * colW;
            var isToday = date == today;
            var label = new TextBlock
            {
                Text = $"{date:ddd} {date.Day}",
                Foreground = isToday ? new SolidColorBrush(Color.FromArgb(255, 0xF2, 0xC6, 0xF0)) : cream,
                FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
                Width = colW,
                TextAlignment = TextAlignment.Center,
            };
            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, 10);
            _header.Children.Add(label);

            if (isToday)
            {
                var tint = new Rectangle { Width = colW, Height = totalH, Fill = new SolidColorBrush(Color.FromArgb(18, 0xF2, 0xC6, 0xF0)), IsHitTestVisible = false };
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
            var hl = new Rectangle { Width = colW * 7, Height = 1, Fill = line, IsHitTestVisible = false };
            Canvas.SetLeft(hl, GutterWidth);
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
            var now = new Rectangle { Width = colW, Height = 2, Fill = new SolidColorBrush(Color.FromArgb(255, 0xF2, 0xC6, 0xF0)), IsHitTestVisible = false };
            Canvas.SetLeft(now, GutterWidth + todayIndex * colW);
            Canvas.SetTop(now, minutes * MinuteHeight);
            _canvas.Children.Add(now);
        }
    }

    private CursorBorder CreateBlockView(ScheduleBlock b)
    {
        var locked = b.IsAssigned;
        var title = new TextBlock { Text = b.Title, FontWeight = FontWeights.SemiBold, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = new SolidColorBrush(Colors.White) };
        var time = new TextBlock
        {
            Text = $"{b.StartTime:HH\\:mm}-{b.StartTime.AddMinutes(b.DurationMin):HH\\:mm}",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)),
        };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        if (locked) top.Children.Add(new FontIcon { Glyph = "", FontSize = 11, Foreground = new SolidColorBrush(Colors.White) });
        top.Children.Add(title);
        var content = new StackPanel { Children = { top } };
        if (b.DurationMin >= 30) content.Children.Add(time);

        var view = new CursorBorder
        {
            Background = CategoryColors.Brush(b.Category),
            BorderBrush = _warned.Contains(b.Id) ? new SolidColorBrush(Color.FromArgb(255, 0xF0, 0xC0, 0x60)) : new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)),
            BorderThickness = new Thickness(_warned.Contains(b.Id) ? 2 : 1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            Children = { content },
            Tag = b,
            Opacity = locked ? 0.85 : 1,
        };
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

    private void Place(FrameworkElement view, ScheduleBlock b)
    {
        var colW = ColumnWidth;
        view.Width = colW - 6;
        view.Height = Math.Max(12, b.DurationMin * MinuteHeight - 2);
        Canvas.SetLeft(view, GutterWidth + (b.Weekday - 1) * colW + 3);
        Canvas.SetTop(view, b.StartMinute() * MinuteHeight + 1);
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
        Place(_drag.View, preview);
        var overlaps = ScheduleValidator.OverlapsWith(preview, _blocks).Count > 0;
        _drag.View.BorderBrush = new SolidColorBrush(overlaps ? Color.FromArgb(255, 0xF0, 0xC0, 0x60) : Color.FromArgb(255, 0xF1, 0xEE, 0xE9));
        _drag.View.BorderThickness = new Thickness(2);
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
