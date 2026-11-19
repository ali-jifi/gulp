using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.UI.Xaml.Media;
using TimeQuest.App.Converters;
using TimeQuest.App.Data;
using TimeQuest.App.Services;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.ViewModels;

public sealed partial class QuestDetailViewModel(
    IQuestService quests, IScheduleService schedule, IAiScheduleService ai, ITrackingService tracking, AppState state, IAnalytics analytics)
    : ObservableObject
{
    public static IReadOnlyList<string> EffortOptions { get; } = ["Too easy", "Just right", "Too hard"];

    // Why this block: the AI proposal's rationale (schedule_blocks.source_proposal_id).
    [ObservableProperty] public partial string? AiRationale { get; set; }
    [ObservableProperty] public partial IReadOnlyList<GuidelineItem> AiGuidelines { get; set; } = [];

    // Post-quest rating (quest_feedback), optional and editable later.
    [ObservableProperty] public partial bool IsCompleted { get; set; }
    [ObservableProperty] public partial bool IsRatingOpen { get; set; }
    [ObservableProperty] public partial string? RatingSummary { get; set; }
    [ObservableProperty] public partial int EffortIndex { get; set; } = 1;
    [ObservableProperty] public partial int EnergyIndex { get; set; } = 2;
    [ObservableProperty] public partial int PerformanceIndex { get; set; } = -1;
    [ObservableProperty] public partial string RatingNote { get; set; } = "";
    [ObservableProperty] public partial string? RatingError { get; set; }
    [ObservableProperty] public partial bool IsSavingRating { get; set; }

    public bool ShowPerformance => Category.CountsTowardScreenTime();
    public bool CanRate => !state.IsOffline;
    private QuestFeedback? _feedback;

    [ObservableProperty] public partial QuestInstance? Quest { get; set; }
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial Category Category { get; set; }
    [ObservableProperty] public partial string WhenText { get; set; } = "";
    [ObservableProperty] public partial string StatusText { get; set; } = "";
    [ObservableProperty] public partial string? CoachNote { get; set; }
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial string XpPreviewText { get; set; } = "";
    [ObservableProperty] public partial string XpBreakdownText { get; set; } = "";
    [ObservableProperty] public partial string WindowText { get; set; } = "";
    [ObservableProperty] public partial string? BreaksText { get; set; }
    [ObservableProperty] public partial string? ResultText { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool IsStarted { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompleteCommand), nameof(SkipCommand), nameof(StartCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompleteCommand))]
    public partial bool CanComplete { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SkipCommand), nameof(StartCommand))]
    public partial bool IsScheduled { get; set; }

    public SolidColorBrush CategoryBrush => CategoryColors.Brush(Category);
    public IReadOnlyList<SkipReason> SkipReasons { get; } = Enum.GetValues<SkipReason>();
    [ObservableProperty] public partial SkipReason SelectedSkipReason { get; set; } = SkipReason.Rest;

    partial void OnCategoryChanged(Category value)
    {
        OnPropertyChanged(nameof(CategoryBrush));
        OnPropertyChanged(nameof(ShowPerformance));
    }

    public async Task LoadAsync(Guid questId, bool startNow)
    {
        Error = ResultText = AiRationale = RatingSummary = RatingError = null;
        AiGuidelines = [];
        IsRatingOpen = false;
        _feedback = null;
        IsBusy = true;
        try
        {
            Quest = await quests.GetQuestAsync(questId);
            if (Quest is null)
            {
                Error = "This quest isn't available (it may have been removed by a schedule change).";
                return;
            }
            var block = Quest.BlockId is { } bid ? (await schedule.GetBlocksAsync()).FirstOrDefault(b => b.Id == bid) : null;
            CoachNote = block is { IsAssigned: true } ? block.Notes : null;
            Notes = block is { IsAssigned: false } ? block.Notes : null;
            Title = Quest.Title ?? block?.Title ?? "Quest";
            Category = Quest.Category ?? block?.Category ?? Category.Game;
            await RefreshDerivedAsync();
            if (startNow && IsScheduled) Start();
            if (block?.SourceProposalId is { } pid) await LoadRationaleAsync(pid, block);
            if (IsCompleted) await LoadFeedbackAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Loading quest failed", ex);
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshDerivedAsync()
    {
        var q = Quest!;
        var zone = state.TimeZone;
        var now = DateTimeOffset.UtcNow;
        var start = TimeZones.ToLocal(q.StartsAt, zone);
        var end = TimeZones.ToLocal(q.EndsAt, zone);
        WhenText = $"{start:dddd d MMM}, {start:HH:mm}-{end:HH:mm} ({q.DurationMin} min)";
        IsScheduled = q.Status == QuestStatus.Scheduled;
        IsCompleted = q.Status == QuestStatus.Completed;
        StatusText = q.Status switch
        {
            QuestStatus.Completed => $"Completed at {TimeZones.ToLocal(q.CompletedAt ?? now, zone):HH:mm}",
            QuestStatus.Skipped => $"Skipped ({q.SkipReason?.ToString().ToLowerInvariant()})",
            QuestStatus.Missed => "Missed",
            _ => q.StartsAt > now ? "Upcoming" : q.EndsAt > now ? "In progress" : "Ended - still completable",
        };

        var check = CompletionWindow.Check(q, now);
        CanComplete = check.CanComplete;
        WindowText = check.Reason switch
        {
            CompletionDenialReason.None => $"You can complete this until {TimeZones.ToLocal(check.ClosesAt, zone):ddd HH:mm}.",
            CompletionDenialReason.TooEarly => $"Complete opens at {TimeZones.ToLocal(check.OpensAt, zone):ddd HH:mm} (halfway through the session).",
            CompletionDenialReason.TooLate => $"The completion window closed at {TimeZones.ToLocal(check.ClosesAt, zone):ddd HH:mm}.",
            _ => "",
        };

        // XP preview: balance bonus if this completion newly pairs play with Physical on the quest's day.
        var day = q.LocalDate ?? TimeZones.LocalDate(q.StartsAt, zone);
        var dayStart = TimeZones.ToUtc(day, TimeOnly.MinValue, zone);
        var dayQuests = await quests.GetQuestsAsync(dayStart, dayStart.AddDays(1));
        var completed = dayQuests.Where(d => d.Status == QuestStatus.Completed && d.Id != q.Id && d.Category is not null).Select(d => d.Category!.Value).ToList();
        var already = completed.Any(c => c.IsPlay()) && completed.Contains(Category.Physical);
        var earns = XpCalculator.EarnsBalanceBonus(Category, completed, already);
        var stats = state.Stats;
        var dayXp = day == TimeZones.LocalDate(now, zone) ? stats.DayXp : 0;
        var preview = XpCalculator.Preview(Category, q.DurationMin, stats.StreakDays, dayXp, earns);
        XpPreviewText = q.Status == QuestStatus.Scheduled ? $"+{preview.Total} XP" : "";
        var parts = new List<string> { $"{preview.BaseXp} base" };
        if (preview.StreakBonusXp > 0) parts.Add($"{preview.StreakBonusXp} streak (+{XpCalculator.StreakBonusPercent(stats.StreakDays)}%)");
        if (preview.BalanceBonusXp > 0) parts.Add($"{preview.BalanceBonusXp} balance bonus");
        XpBreakdownText = string.Join(" + ", parts) + (preview.Capped ? $" (daily cap {XpCalculator.DailyCap} reached)" : "");

        var profile = state.Profile;
        if (Category.IsPlay() && profile is not null)
        {
            var breaks = BreakScheduler.Schedule([ScheduledQuest.From(q with { Title = Title, Category = Category })], profile.BreakEveryMin, profile.BreakLenMin);
            BreaksText = breaks.Count == 0 ? null
                : "Breaks: " + string.Join(", ", breaks.Select(b => $"{TimeZones.ToLocal(b.StartsAt, zone):HH:mm} {b.Prompt.Title.ToLowerInvariant()}"));
        }
        else
        {
            BreaksText = null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Start()
    {
        IsStarted = true;
        ResultText = BreaksText is null ? "Session started. Good luck!" : $"Session started. {BreaksText}. You'll get a reminder for each.";
    }

    private bool CanStart() => IsScheduled && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCompleteNow))]
    private async Task CompleteAsync()
    {
        if (Quest is null) return;
        IsBusy = true;
        Error = null;
        try
        {
            var res = await quests.CompleteAsync(Quest.Id);
            Quest = res.Quest.ToModel();
            state.ApplyStats(res.Stats);
            ResultText = res.XpTotalAwarded == 0
                ? "Completed. Daily XP cap reached, so no XP this time."
                : $"Completed! +{res.XpTotalAwarded} XP (" + string.Join(", ", res.XpAwarded.Select(a => $"{a.Kind.Replace('_', ' ')} {a.Amount}")) + ")";
            analytics.Capture(AnalyticsEvents.QuestCompleted, new Dictionary<string, object?>
            {
                ["category"] = DbEnum.ToDb(Category), ["xp"] = res.XpTotalAwarded, ["duration_min"] = Quest.DurationMin,
            });
            WeakReferenceMessenger.Default.Send(new ScheduleChangedMessage(Remote: false));
            await RefreshDerivedAsync();
            // Optional rating, shown inline under the XP result so it never hides or delays it.
            OpenRating();
        }
        catch (ApiException ex) when (ex.Code == "outside_window")
        {
            var opens = ex.DetailTime("opens_at");
            Error = opens is { } o && o > DateTimeOffset.UtcNow
                ? $"Too early: complete opens at {TimeZones.ToLocal(o, state.TimeZone):HH:mm}."
                : "The completion window for this quest has closed.";
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanCompleteNow() => CanComplete && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task SkipAsync()
    {
        if (Quest is null) return;
        IsBusy = true;
        Error = null;
        try
        {
            Quest = await quests.SkipAsync(Quest.Id, SelectedSkipReason);
            ResultText = "Skipped. No XP, and it counts against today's streak threshold.";
            analytics.Capture(AnalyticsEvents.QuestSkipped, new Dictionary<string, object?> { ["reason"] = DbEnum.ToDb(SelectedSkipReason), ["category"] = DbEnum.ToDb(Category) });
            WeakReferenceMessenger.Default.Send(new ScheduleChangedMessage(Remote: false));
            await state.RefreshStatsAsync();
            await RefreshDerivedAsync();
        }
        catch (Exception ex)
        {
            Error = ex is ApiException { Code: "outside_window" } ? "This quest can no longer be skipped." : ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Resolves the block's rationale from its proposal (cached per proposal), matched by title, weekday and start.</summary>
    private async Task LoadRationaleAsync(Guid proposalId, ScheduleBlock block)
    {
        try
        {
            if (await ai.GetProposalAsync(proposalId) is not { } p) return;
            var r = ProposalMatcher.Find(block, p.ProposedBlocks, p.Kind == "adaptive" ? p.Changes : null, p.AcceptedChangeIndexes);
            if (r is null) return;
            AiRationale = r.Text;
            AiGuidelines = GuidelineCatalog.Resolve(r.GuidelineIds).Select(g => new GuidelineItem(g.Statement, g.Source)).ToList();
        }
        catch (Exception ex)
        {
            Log.Error("Loading block rationale failed", ex);
        }
    }

    private async Task LoadFeedbackAsync()
    {
        try
        {
            OnPropertyChanged(nameof(CanRate));
            _feedback = await tracking.GetFeedbackAsync(Quest!.Id);
            RatingSummary = Summarize(_feedback);
        }
        catch (Exception ex)
        {
            Log.Error("Loading quest feedback failed", ex);
        }
    }

    [RelayCommand]
    private void OpenRating()
    {
        var f = _feedback;
        EffortIndex = f is null ? 1 : (int)f.Effort;
        EnergyIndex = (f?.Energy ?? 3) - 1;
        PerformanceIndex = f?.Performance is { } p ? p - 1 : -1;
        RatingNote = f?.Note ?? "";
        RatingError = null;
        IsRatingOpen = true;
        OnPropertyChanged(nameof(CanRate));
    }

    [RelayCommand]
    private void CloseRating() => IsRatingOpen = false;

    [RelayCommand]
    private async Task SaveRatingAsync()
    {
        if (Quest is null) return;
        if (EffortIndex < 0 || EnergyIndex < 0)
        {
            RatingError = "Pick how hard it felt and your energy.";
            return;
        }
        IsSavingRating = true;
        RatingError = null;
        try
        {
            var feedback = new QuestFeedback(Quest.Id, (EffortRating)EffortIndex, EnergyIndex + 1,
                ShowPerformance && PerformanceIndex >= 0 ? PerformanceIndex + 1 : null, RatingNote.Length == 0 ? null : RatingNote);
            var edit = _feedback is not null;
            _feedback = await tracking.SaveFeedbackAsync(feedback);
            RatingSummary = Summarize(_feedback);
            IsRatingOpen = false;
            analytics.Capture(AnalyticsEvents.QuestRated, new Dictionary<string, object?>
            {
                ["category"] = DbEnum.ToDb(Category), ["effort"] = DbEnum.ToDb(feedback.Effort), ["energy"] = feedback.Energy,
                ["performance"] = feedback.Performance, ["has_note"] = feedback.Note is not null, ["edit"] = edit,
            });
        }
        catch (Exception ex)
        {
            Log.Error("Saving quest feedback failed", ex);
            RatingError = ex.Message;
        }
        finally
        {
            IsSavingRating = false;
        }
    }

    private static string? Summarize(QuestFeedback? f) => f is null ? null
        : $"{EffortOptions[(int)f.Effort]} · energy {f.Energy}/5" + (f.Performance is { } p ? $" · performance {p}/5" : "")
          + (string.IsNullOrWhiteSpace(f.Note) ? "" : $" · \"{f.Note}\"");
}
