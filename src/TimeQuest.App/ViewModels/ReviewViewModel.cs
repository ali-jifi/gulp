using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;
using TimeQuest.App.Data;
using TimeQuest.App.Services;
using TimeQuest.App.Themes;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.ViewModels;

/// <summary>Week-over-week change: arrow text colored green (better), red (worse) or muted.</summary>
public sealed record DeltaItem(string Text, Trend Trend)
{
    public Brush Brush => LunaTheme.Brush(Trend switch
    {
        Trend.Better => "LunaXpBrush",
        Trend.Worse => "LunaDangerBrush",
        _ => "LunaMutedTextBrush",
    });

    public static DeltaItem Of(double? delta, string unit = "", bool higherIsBetter = true) =>
        new(delta is null ? "" : ReviewMath.DeltaText(delta, unit) + " vs last week", ReviewMath.TrendOf(delta, higherIsBetter));
}

public sealed record BarRow(string Label, double Value, string Text, string? Category = null);

public sealed record FlagItem(string Title, string Detail);

public sealed record SkippedRow(string Title, string Category, string Text);

public sealed partial class ReviewViewModel(IAiScheduleService ai, AppState state, IAnalytics analytics) : ObservableObject
{
    private WeeklyReview? _review;

    public ObservableCollection<FlagItem> Flags { get; } = [];
    public ObservableCollection<BarRow> Categories { get; } = [];
    public ObservableCollection<BarRow> Minutes { get; } = [];
    public ObservableCollection<SkippedRow> MostSkipped { get; } = [];
    public ObservableCollection<BarRow> SkipTimes { get; } = [];
    public ObservableCollection<BarRow> SkipReasons { get; } = [];
    public ObservableCollection<BarRow> Effort { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WeekLabel))]
    [NotifyCanExecuteChangedFor(nameof(NextWeekCommand), nameof(PreviousWeekCommand))]
    public partial DateOnly WeekStart { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextWeekCommand), nameof(PreviousWeekCommand), nameof(SuggestCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetails), nameof(ShowEmpty))]
    public partial bool HasReview { get; set; }

    /// <summary>No quests, ratings, sleep or check-in: show one friendly message instead of empty charts.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetails), nameof(ShowEmpty))]
    public partial bool IsEmptyWeek { get; set; }

    [ObservableProperty] public partial bool HasFlags { get; set; }
    public bool ShowDetails => HasReview && !IsEmptyWeek;
    public bool ShowEmpty => HasReview && IsEmptyWeek;
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool IsOffline { get; set; }
    [ObservableProperty] public partial string? Burnout { get; set; }
    [ObservableProperty] public partial string CompletionText { get; set; } = "-";
    [ObservableProperty] public partial string CompletionDetail { get; set; } = "";
    [ObservableProperty] public partial double CompletionValue { get; set; }
    [ObservableProperty] public partial DeltaItem CompletionDelta { get; set; } = DeltaItem.Of(null);
    [ObservableProperty] public partial string ScreenText { get; set; } = "";
    [ObservableProperty] public partial DeltaItem ScreenDelta { get; set; } = DeltaItem.Of(null);
    [ObservableProperty] public partial string BreakText { get; set; } = "";
    [ObservableProperty] public partial double BreakValue { get; set; }
    [ObservableProperty] public partial string StreakText { get; set; } = "";
    [ObservableProperty] public partial bool HasSkips { get; set; }
    [ObservableProperty] public partial string EnergyText { get; set; } = "-";
    [ObservableProperty] public partial DeltaItem EnergyDelta { get; set; } = DeltaItem.Of(null);
    [ObservableProperty] public partial string PerformanceText { get; set; } = "-";
    [ObservableProperty] public partial string FeedbackCountText { get; set; } = "";
    [ObservableProperty] public partial string SleepText { get; set; } = "-";
    [ObservableProperty] public partial string SleepDetail { get; set; } = "";
    [ObservableProperty] public partial DeltaItem SleepDelta { get; set; } = DeltaItem.Of(null);
    [ObservableProperty] public partial string CheckinText { get; set; } = "";
    [ObservableProperty] public partial bool HasCheckin { get; set; }
    [ObservableProperty] public partial DeltaItem FatigueDelta { get; set; } = DeltaItem.Of(null);
    [ObservableProperty] public partial DeltaItem SorenessDelta { get; set; } = DeltaItem.Of(null);
    [ObservableProperty] public partial DeltaItem SatisfactionDelta { get; set; } = DeltaItem.Of(null);

    public DateOnly CurrentWeekStart => WeekMath.CurrentWeek(DateTimeOffset.UtcNow, state.TimeZone).StartDate;
    public string WeekLabel => WeekStart == default ? "" : $"{WeekStart:MMM d} - {WeekStart.AddDays(6):MMM d, yyyy}{(WeekStart == CurrentWeekStart ? " (this week, so far)" : "")}";
    /// <summary>The reviewed week is past: suggestions are only made for finished weeks (propose-adaptation).</summary>
    public bool IsPastWeek => WeekStart < CurrentWeekStart;

    /// <summary>Opens on the last completed week (the server default).</summary>
    public async Task LoadAsync(DateOnly? week = null)
    {
        WeekStart = week ?? CurrentWeekStart.AddDays(-7);
        analytics.Capture(AnalyticsEvents.ReviewOpened, new Dictionary<string, object?> { ["weeks_ago"] = (CurrentWeekStart.DayNumber - WeekStart.DayNumber) / 7 });
        await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        IsBusy = true;
        Error = null;
        try
        {
            _review = await ai.GetWeeklyReviewAsync(WeekStart);
            Apply();
        }
        catch (OfflineException)
        {
            _review = null;
            HasReview = false;
        }
        catch (Exception ex)
        {
            Log.Error("Loading weekly review failed", ex);
            Error = ex.Message;
            HasReview = false;
        }
        finally
        {
            IsOffline = state.IsOffline;
            IsBusy = false;
            OnPropertyChanged(nameof(IsPastWeek));
            SuggestCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private Task PreviousWeekAsync()
    {
        WeekStart = WeekStart.AddDays(-7);
        return ReloadAsync();
    }

    private bool CanGoPrevious() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private Task NextWeekAsync()
    {
        WeekStart = WeekStart.AddDays(7);
        return ReloadAsync();
    }

    private bool CanGoNext() => !IsBusy && WeekStart < CurrentWeekStart;

    [RelayCommand(CanExecute = nameof(CanSuggest))]
    private void Suggest() => App.Get<Navigator>().To(typeof(Views.ProposalPage), ProposalArgs.Adapt(WeekStart));

    private bool CanSuggest() => !IsBusy && !state.IsOffline && IsPastWeek;

    /// <summary>Rebuilds the presentation (also after a theme switch, since delta and category colors are theme brushes).</summary>
    public void Apply()
    {
        if (_review is not { } r) return;
        HasReview = true;
        var c = r.Completion;
        CompletionText = c.Rate is { } rate ? $"{rate}%" : "-";
        CompletionValue = (c.Rate ?? 0) / 100.0;
        CompletionDetail = c.Total == 0 ? "No quests this week."
            : $"{c.Completed} of {c.Total} done · {c.Skipped} skipped · {c.Missed} missed" + (c.Scheduled > 0 ? $" · {c.Scheduled} still to come" : "");
        CompletionDelta = DeltaItem.Of(r.Deltas.CompletionRate, "pts");
        StreakText = r.StreakDays == 1 ? "1-day streak" : $"{r.StreakDays}-day streak";

        Categories.Clear();
        foreach (var cat in r.ByCategory)
            Categories.Add(new BarRow(cat.Category, (cat.Rate ?? 0) / 100.0,
                cat.Total == 0 ? "none planned" : $"{cat.Completed}/{cat.Total} · {cat.CompletedMin} of {cat.PlannedMin} min", cat.Category));

        var planned = r.ByCategory.Sum(x => x.PlannedMin);
        var done = r.ByCategory.Sum(x => x.CompletedMin);
        Minutes.Clear();
        Minutes.Add(new BarRow("Planned", planned == 0 ? 0 : 1, ReviewMath.Duration(planned)));
        Minutes.Add(new BarRow("Done", planned == 0 ? 0 : (double)done / planned, ReviewMath.Duration(done)));
        ScreenText = $"Screen time completed: {ReviewMath.Duration(r.ScreenMinCompleted)}";
        ScreenDelta = DeltaItem.Of(r.Deltas.ScreenMinCompleted, "min", higherIsBetter: false);
        BreakText = r.BreakAck.Expected == 0 ? "No breaks due" : $"{r.BreakAck.Acknowledged} of {r.BreakAck.Expected} breaks taken ({r.BreakAck.Rate}%)";
        BreakValue = (r.BreakAck.Rate ?? 0) / 100.0;

        MostSkipped.Clear();
        foreach (var s in r.MostSkippedBlocks)
            MostSkipped.Add(new SkippedRow(s.Title, s.Category, string.Join(" · ", new[] { Count(s.Skipped, "skipped"), Count(s.Missed, "missed") }.Where(x => x.Length > 0))));
        Fill(SkipTimes, r.SkipsByTimeOfDay, ["morning", "afternoon", "evening", "night"]);
        Fill(SkipReasons, r.SkipReasons, ["sick", "school", "rest", "other"]);
        HasSkips = r.MostSkippedBlocks.Count > 0 || r.SkipsByTimeOfDay.Values.Any(v => v > 0) || r.SkipReasons.Values.Any(v => v > 0);

        var f = r.Feedback;
        EnergyText = f.AvgEnergy is { } e ? $"{e.ToString("0.0", CultureInfo.InvariantCulture)} / 5" : "-";
        EnergyDelta = DeltaItem.Of(r.Deltas.AvgEnergy);
        PerformanceText = f.AvgPerformance is { } p ? $"{p.ToString("0.0", CultureInfo.InvariantCulture)} / 5" : "-";
        FeedbackCountText = f.Count == 0 ? "No sessions rated yet. Rate a quest after completing it." : $"From {f.Count} rated session{(f.Count == 1 ? "" : "s")}";
        Fill(Effort, f.Effort, ["too_easy", "just_right", "too_hard"]);

        SleepText = r.Sleep.Nights == 0 ? "-" : $"{ReviewMath.Duration(r.Sleep.AvgDurationMin)} a night";
        SleepDetail = r.Sleep.Nights == 0 ? "No nights logged."
            : $"{r.Sleep.Nights} night{(r.Sleep.Nights == 1 ? "" : "s")} logged" + (r.Sleep.AvgQuality is { } q ? $" · quality {q.ToString("0.0", CultureInfo.InvariantCulture)} / 5" : "");
        SleepDelta = DeltaItem.Of(r.Deltas.AvgSleepMin, "min");

        HasCheckin = r.Checkin is not null;
        CheckinText = r.Checkin is { } ci
            ? $"Fatigue {ci.Fatigue}/5 · Soreness {ci.Soreness}/5{(ci.SorenessAreas.Count > 0 ? $" ({string.Join(", ", ci.SorenessAreas)})" : "")} · Satisfaction {ci.Satisfaction}/5"
            : "No check-in for this week.";
        FatigueDelta = DeltaItem.Of(r.Deltas.Fatigue, "fatigue", higherIsBetter: false);
        SorenessDelta = DeltaItem.Of(r.Deltas.Soreness, "soreness", higherIsBetter: false);
        SatisfactionDelta = DeltaItem.Of(r.Deltas.Satisfaction, "satisfaction");

        Flags.Clear();
        Burnout = null;
        foreach (var flag in r.Flags)
        {
            if (flag.Code == "burnout_risk") Burnout = $"Burnout risk: {flag.Detail}. Consider a lighter week with more sleep and recovery.";
            else Flags.Add(new FlagItem(FlagTitle(flag), flag.Detail));
        }
        HasFlags = Flags.Count > 0;
        IsEmptyWeek = c.Total == 0 && f.Count == 0 && r.Sleep.Nights == 0 && r.Checkin is null;
    }

    private static string FlagTitle(ReviewFlag f) => f.Code switch
    {
        "block_too_hard_or_badly_timed" => $"\"{f.Title}\" keeps getting skipped",
        "block_too_easy" => $"\"{f.Title}\" may be too easy",
        "low_recovery" => "Low recovery",
        _ => AnswerOptions.Label(f.Code),
    };

    private static string Count(int n, string what) => n == 0 ? "" : $"{n} {what}";

    private static void Fill(ObservableCollection<BarRow> rows, IReadOnlyDictionary<string, int> counts, string[] keys)
    {
        var max = Math.Max(1, keys.Max(k => counts.GetValueOrDefault(k)));
        rows.Clear();
        foreach (var k in keys)
        {
            var n = counts.GetValueOrDefault(k);
            rows.Add(new BarRow(AnswerOptions.Label(k), (double)n / max, n.ToString(CultureInfo.InvariantCulture)));
        }
    }
}
