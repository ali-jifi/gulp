using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.UI.Xaml.Media;
using TimeQuest.App.Converters;
using TimeQuest.App.Services;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.ViewModels;

public sealed record QuestItem(QuestInstance Quest, string Title, Category Category, string TimeText, string StatusText, bool IsNext)
{
    public SolidColorBrush Brush => CategoryColors.Brush(Category);
    public double Opacity => Quest.Status == QuestStatus.Scheduled ? 1 : 0.55;
}

public sealed record LegendItem(Category Category)
{
    public SolidColorBrush Brush => CategoryColors.Brush(Category);
    public string Text => Category == Category.Recovery ? "Recovery (5 XP flat)" : $"{Category} ({XpCalculator.RatePer30Min(Category)} XP / 30 min)";
    public static IReadOnlyList<LegendItem> All { get; } = Enum.GetValues<Category>().Select(c => new LegendItem(c)).ToList();
}

public sealed partial class WeekViewModel(IScheduleService schedule, IQuestService quests, AppState state, IAnalytics analytics) : ObservableObject
{
    private List<QuestInstance> _weekQuests = [];

    public List<ScheduleBlock> Blocks { get; private set; } = [];
    public ObservableCollection<QuestItem> Today { get; } = [];
    public AppState State => state;

    [ObservableProperty] public partial DateOnly WeekStart { get; set; }
    [ObservableProperty] public partial string? OverlapWarning { get; set; }
    [ObservableProperty] public partial string? ScreenTimeWarning { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial bool HasNoBlocks { get; set; }

    public bool IsReadOnly => state.IsOffline;
    public TimeZoneInfo Zone => state.TimeZone;
    public DateTimeOffset NowLocal => TimeZones.ToLocal(DateTimeOffset.UtcNow, Zone);
    public IEnumerable<Guid> OverlappingIds { get; private set; } = [];

    public async Task LoadAsync()
    {
        IsBusy = true;
        Error = null;
        try
        {
            Blocks = (await schedule.GetBlocksAsync()).ToList();
            var week = WeekMath.CurrentWeek(DateTimeOffset.UtcNow, Zone);
            WeekStart = week.StartDate;
            _weekQuests = (await quests.GetQuestsAsync(week.Start, week.End)).ToList();
            BuildToday();
            Validate();
        }
        catch (Exception ex)
        {
            Log.Error("Loading week failed", ex);
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(IsReadOnly));
        }
    }

    /// <summary>Errors from <see cref="ScheduleValidator.ValidateBlock"/> as text, or null if the block is valid.</summary>
    public static string? Problem(ScheduleBlock b)
    {
        if (string.IsNullOrWhiteSpace(b.Title)) return "Give the block a title.";
        if (b.Title.Length > 80) return "Titles are limited to 80 characters.";
        var errors = ScheduleValidator.ValidateBlock(b);
        if (errors.Contains(BlockError.DurationOutOfRange)) return "Blocks are 15 to 240 minutes long.";
        if (errors.Contains(BlockError.EndsAfterMidnight)) return "A block can't run past midnight.";
        return errors.Count > 0 ? "Pick a valid day." : null;
    }

    public async Task<bool> SaveAsync(ScheduleBlock block, bool isNew)
    {
        Error = Problem(block);
        if (Error is not null) return false;
        try
        {
            var wasEmpty = Blocks.Count == 0;
            var saved = isNew ? await schedule.CreateBlockAsync(block) : await schedule.UpdateBlockAsync(block);
            Blocks.RemoveAll(b => b.Id == saved.Id);
            Blocks.Add(saved);
            if (wasEmpty) analytics.Capture(AnalyticsEvents.WeekPopulated, new Dictionary<string, object?> { ["source"] = "manual" });
            Validate();
            WeakReferenceMessenger.Default.Send(new ScheduleChangedMessage(Remote: false));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Saving block failed", ex);
            Error = ex.Message;
            return false;
        }
    }

    public async Task<bool> DeleteAsync(ScheduleBlock block)
    {
        if (block.IsAssigned)
        {
            Error = "Coach-assigned blocks can't be deleted.";
            return false;
        }
        try
        {
            await schedule.DeleteBlockAsync(block.Id);
            Blocks.RemoveAll(b => b.Id == block.Id);
            Validate();
            WeakReferenceMessenger.Default.Send(new ScheduleChangedMessage(Remote: false));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Deleting block failed", ex);
            Error = ex.Message;
            return false;
        }
    }

    /// <summary>This week's quest generated from the block (today's or the next one, else the last).</summary>
    public QuestInstance? QuestFor(ScheduleBlock block)
    {
        var list = _weekQuests.Where(q => q.BlockId == block.Id).OrderBy(q => q.StartsAt).ToList();
        return list.FirstOrDefault(q => q.EndsAt + CompletionWindow.GraceAfterEnd >= DateTimeOffset.UtcNow) ?? list.LastOrDefault();
    }

    public ScheduleBlock NewBlock(int weekday, int startMinute) =>
        new(Guid.Empty, state.Profile?.Id ?? Guid.Empty, "", Category.Game, weekday, new TimeOnly(startMinute / 60, startMinute % 60),
            Math.Min(60, 24 * 60 - startMinute));

    private void BuildToday()
    {
        var now = DateTimeOffset.UtcNow;
        var today = TimeZones.LocalDate(now, Zone);
        var todays = _weekQuests.Where(q => (q.LocalDate ?? TimeZones.LocalDate(q.StartsAt, Zone)) == today).OrderBy(q => q.StartsAt).ToList();
        var next = todays.FirstOrDefault(q => q.Status == QuestStatus.Scheduled && q.EndsAt > now);
        Today.Clear();
        foreach (var q in todays)
        {
            var start = TimeZones.ToLocal(q.StartsAt, Zone);
            var end = TimeZones.ToLocal(q.EndsAt, Zone);
            var status = q.Status switch
            {
                QuestStatus.Completed => "Completed",
                QuestStatus.Skipped => $"Skipped ({q.SkipReason})",
                QuestStatus.Missed => "Missed",
                _ when q.StartsAt <= now && now < q.EndsAt => "In progress",
                _ when q == next => "Up next",
                _ => "",
            };
            Today.Add(new QuestItem(q, q.Title ?? "Quest", q.Category ?? Category.Game, $"{start:HH:mm}-{end:HH:mm}", status, q == next));
        }
    }

    private void Validate()
    {
        HasNoBlocks = Blocks.Count == 0;
        var result = ScheduleValidator.Validate(Blocks, state.Profile?.DailyScreenCapMin ?? Defaults.DailyScreenCapMin);
        OverlappingIds = result.Overlaps.SelectMany(o => new[] { o.First.Id, o.Second.Id }).Distinct().ToList();
        OverlapWarning = result.Overlaps.Count == 0 ? null
            : $"{result.Overlaps.Count} overlapping block pair(s): " + string.Join("; ", result.Overlaps.Take(3).Select(o =>
                $"{o.First.Title} / {o.Second.Title} ({IsoWeekday.ToDayOfWeek(o.First.Weekday).ToString()[..3]})"));
        ScreenTimeWarning = result.ScreenTimeWarnings.Count == 0 ? null
            : "Over your daily screen-time limit on " + string.Join(", ", result.ScreenTimeWarnings.Select(w =>
                $"{IsoWeekday.ToDayOfWeek(w.Weekday).ToString()[..3]} (+{w.OverByMin} min)"));
    }
}
