using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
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

/// <summary>What the proposal page should do: generate an initial week from answers, or suggest changes after a week.</summary>
public sealed record ProposalArgs(OnboardingAnswers? Answers, DateOnly? Week, bool Adaptive, string Source)
{
    public static ProposalArgs Initial(OnboardingAnswers answers, string source) => new(answers, null, false, source);
    public static ProposalArgs Adapt(DateOnly? week) => new(null, week, true, "review");
}

public sealed record GuidelineItem(string Statement, string Source);

public sealed record ProposalBlockItem(string Title, Category Category, string TimeText, string? Rationale, IReadOnlyList<GuidelineItem> Guidelines)
{
    public SolidColorBrush Brush => CategoryColors.Brush(Category);
    public string CategoryText => Category.ToString();
    public bool HasGuidelines => Guidelines.Count > 0;
}

public sealed record ProposalDay(string Header, string Summary, IReadOnlyList<ProposalBlockItem> Blocks);

public sealed partial class ChangeItem(int index, string action, Category category, string? before, string? after, string reason,
    IReadOnlyList<GuidelineItem> guidelines) : ObservableObject
{
    public int Index { get; } = index;
    public string ActionText { get; } = action switch { "add" => "Add", "remove" => "Remove", _ => "Change" };
    public string Glyph { get; } = action switch { "add" => "", "remove" => "", _ => "" };
    public Category Category { get; } = category;
    public string? Before { get; } = before;
    public string? After { get; } = after;
    public string Reason { get; } = reason;
    public IReadOnlyList<GuidelineItem> Guidelines { get; } = guidelines;
    public bool HasGuidelines => Guidelines.Count > 0;
    public bool HasBefore => Before is not null;
    public bool HasAfter => After is not null;
    public bool HasBoth => Before is not null && After is not null;
    public SolidColorBrush Brush => CategoryColors.Brush(Category);

    [ObservableProperty] public partial bool IsSelected { get; set; } = true;
}

/// <summary>Reviews an AI proposal (initial or adaptive), then accepts/rejects it through respond-proposal.</summary>
public sealed partial class ProposalViewModel(IAiScheduleService ai, AppState state, IAnalytics analytics) : ObservableObject
{
    private int _run;
    private Guid? _proposalId;
    private int _changeCount;

    public ProposalArgs? Args { get; private set; }
    public ObservableCollection<ProposalDay> Days { get; } = [];
    public ObservableCollection<ChangeItem> Changes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowActions))]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand), nameof(RejectCommand), nameof(RegenerateCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial string BusyText { get; set; } = "";
    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial string Title { get; set; } = "Your AI schedule";
    [ObservableProperty] public partial string? Note { get; set; }
    [ObservableProperty] public partial string? ErrorTitle { get; set; }
    [ObservableProperty] public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowActions), nameof(IsInitial), nameof(IsAdaptive))]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand), nameof(RejectCommand))]
    public partial bool HasProposal { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RegenerateCommand))]
    public partial bool CanRegenerate { get; set; }

    [ObservableProperty] public partial bool ShowQuestionnaireLink { get; set; }
    [ObservableProperty] public partial string AcceptText { get; set; } = "Accept schedule";

    public bool IsInitial => HasProposal && Args is { Adaptive: false };
    public bool IsAdaptive => HasProposal && Args is { Adaptive: true };
    public bool ShowActions => HasProposal && !IsBusy;
    public bool IsOffline => state.IsOffline;
    public bool FromOnboarding => Args?.Source == "onboarding";

    /// <summary>Raised after a successful accept/reject with a message for the shell.</summary>
    public event EventHandler<string>? Done;

    public async Task StartAsync(ProposalArgs args)
    {
        Args = args;
        OnPropertyChanged(nameof(FromOnboarding));
        await GenerateAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRegenerateNow))]
    private Task RegenerateAsync() => GenerateAsync();

    private bool CanRegenerateNow() => CanRegenerate && !IsBusy;

    private async Task GenerateAsync()
    {
        if (Args is null) return;
        var run = ++_run;
        ErrorTitle = ErrorMessage = Note = null;
        HasProposal = false;
        CanRegenerate = false;
        ShowQuestionnaireLink = false;
        Days.Clear();
        Changes.Clear();
        Title = Args.Adaptive ? "Suggested changes" : "Your AI schedule";
        IsBusy = true;
        BusyText = Args.Adaptive
            ? "Looking at last week and preparing suggestions. This can take up to a minute..."
            : "Building your week from your answers. This can take up to a minute...";
        var watch = Stopwatch.StartNew();
        try
        {
            if (Args.Adaptive)
            {
                var res = await ai.ProposeAdaptationAsync(Args.Week);
                if (run != _run) return;
                ShowAdaptive(res);
                Capture(AnalyticsEvents.ScheduleGenerated, new()
                {
                    ["kind"] = "adaptive", ["changes"] = res.Changes.Count, ["existing"] = res.Existing, ["seconds"] = (int)watch.Elapsed.TotalSeconds,
                });
            }
            else
            {
                var res = await ai.GenerateAsync(Args.Answers!);
                if (run != _run) return;
                ShowInitial(res);
                CanRegenerate = true;
                Capture(AnalyticsEvents.ScheduleGenerated, new()
                {
                    ["kind"] = "initial", ["blocks"] = res.Blocks.Count, ["source"] = Args.Source, ["seconds"] = (int)watch.Elapsed.TotalSeconds,
                });
            }
        }
        catch (Exception ex)
        {
            if (run != _run) return;
            Log.Error("Generating a proposal failed", ex);
            ShowError(ex);
        }
        finally
        {
            if (run == _run) IsBusy = false;
        }
    }

    private void ShowInitial(GenerateScheduleResponse res)
    {
        _proposalId = res.ProposalId;
        Title = "Your AI schedule";
        Summary = res.Summary;
        AcceptText = "Accept schedule";
        Note = "Accepting replaces your own blocks with this week. Coach-assigned blocks stay, and you can edit everything afterwards.";
        foreach (var day in res.Blocks.GroupBy(b => b.Weekday).OrderBy(g => g.Key))
        {
            var blocks = day.OrderBy(b => b.StartTime, StringComparer.Ordinal).Select(b => new ProposalBlockItem(
                b.Title, ParseCategory(b.Category), TimeText(b.StartTime, b.DurationMin), b.Rationale, Guidelines(b.GuidelineIds))).ToList();
            var minutes = day.Sum(b => b.DurationMin);
            Days.Add(new ProposalDay(IsoWeekday.ToDayOfWeek(day.Key).ToString(), $"{blocks.Count} block{(blocks.Count == 1 ? "" : "s")} · {Hours(minutes)}", blocks));
        }
        HasProposal = true;
    }

    private void ShowAdaptive(ProposeAdaptationResponse res)
    {
        _proposalId = res.ProposalId;
        _changeCount = res.Changes.Count;
        Title = res.WeekStart is { } ws && DateOnly.TryParse(ws, out var w) ? $"Suggested changes after the week of {w:MMM d}" : "Suggested changes";
        Summary = res.Summary;
        Note = res.Changes.Count == 0
            ? "No changes suggested: your week looks balanced. Keep it as it is."
            : "Pick the changes you want. Only your own blocks change; coach-assigned blocks are never touched.";
        if (res.Existing) Note = "You already had suggestions for this week, so they're shown again. " + Note;
        for (var i = 0; i < res.Changes.Count; i++)
        {
            var c = res.Changes[i];
            var cat = ParseCategory((c.After ?? c.Before)?.Category ?? "Game");
            Changes.Add(new ChangeItem(i, c.Action, cat, Describe(c.Before), Describe(c.After), c.Reason, Guidelines(c.GuidelineIds)));
        }
        UpdateAcceptText();
        foreach (var c in Changes) c.PropertyChanged += (_, _) => UpdateAcceptText();
        HasProposal = true;
    }

    private void UpdateAcceptText()
    {
        var n = Changes.Count(c => c.IsSelected);
        AcceptText = _changeCount == 0 ? "Keep my week" : $"Accept selected ({n} of {_changeCount})";
    }

    private void ShowError(Exception ex)
    {
        CanRegenerate = Args is { Adaptive: false };
        switch (ex)
        {
            case OfflineException:
                ErrorTitle = "You're offline";
                ErrorMessage = "Building a schedule needs a connection. Your answers are kept; try again when you're back online, or pick a template.";
                break;
            case ApiException { Code: "rate_limited" }:
                CanRegenerate = false;
                ErrorTitle = "That's enough schedules for today";
                ErrorMessage = "You can generate 5 schedules in 24 hours. Pick a template for now, or try again tomorrow.";
                break;
            case ApiException { Code: "llm_unavailable" }:
                ErrorTitle = "The schedule assistant is taking a break";
                ErrorMessage = "It couldn't be reached right now. Your answers were saved. Try again in a few minutes, or start from a template.";
                break;
            case ApiException { Code: "llm_invalid_output" }:
                ErrorTitle = "Couldn't fit a week to your limits";
                ErrorMessage = "The assistant's plan didn't pass the schedule checks twice. Try giving it more available time or fewer busy windows, or pick a template.";
                ShowQuestionnaireLink = Args is { Adaptive: false };
                break;
            case ApiException { Code: "onboarding_required" }:
                CanRegenerate = false;
                ErrorTitle = "Answer the questionnaire first";
                ErrorMessage = "Suggestions are based on your goals and limits. It takes about 2 minutes.";
                ShowQuestionnaireLink = true;
                break;
            case ApiException { Code: "timeout" }:
                ErrorTitle = "This is taking too long";
                ErrorMessage = "The assistant didn't answer in time. Try again, or pick a template.";
                CanRegenerate = Args is { Adaptive: false };
                break;
            case ApiException { Code: "invalid_request" } api:
                ErrorTitle = "Some answers need a fix";
                ErrorMessage = string.Join(" ", DetailErrors(api) is { Count: > 0 } list ? list : [api.Message]);
                ShowQuestionnaireLink = true;
                break;
            default:
                ErrorTitle = "Something went wrong";
                ErrorMessage = ex.Message;
                break;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRespond))]
    private Task AcceptAsync() => RespondAsync(accept: true);

    [RelayCommand(CanExecute = nameof(CanRespond))]
    private Task RejectAsync() => RespondAsync(accept: false);

    private bool CanRespond() => HasProposal && !IsBusy;

    private async Task RespondAsync(bool accept)
    {
        if (_proposalId is not { } id || Args is null) return;
        IReadOnlyList<int>? indexes = Args.Adaptive ? Changes.Where(c => c.IsSelected).Select(c => c.Index).ToList() : null;
        ErrorTitle = ErrorMessage = null;
        IsBusy = true;
        BusyText = accept ? "Updating your week..." : "Saving...";
        try
        {
            var res = await ai.RespondAsync(id, accept, accept ? indexes : null);
            var kind = Args.Adaptive ? "adaptive" : "initial";
            if (accept)
            {
                Capture(AnalyticsEvents.ProposalAccepted, new()
                {
                    ["kind"] = kind, ["changes_total"] = _changeCount, ["changes_accepted"] = indexes?.Count, ["blocks"] = res.Blocks.Count,
                });
                if (!Args.Adaptive) Capture(AnalyticsEvents.WeekPopulated, new() { ["source"] = "ai", ["blocks"] = res.Blocks.Count });
            }
            else
            {
                Capture(AnalyticsEvents.ProposalRejected, new() { ["kind"] = kind, ["changes_total"] = _changeCount });
            }
            // Same refresh path as local edits: AppState reloads quests and rebuilds the toast schedule.
            WeakReferenceMessenger.Default.Send(new ScheduleChangedMessage(Remote: false));
            HasProposal = false;
            Done?.Invoke(this, !accept ? "Suggestions dismissed. Your week is unchanged."
                : Args.Adaptive ? $"Applied {indexes!.Count} change{(indexes.Count == 1 ? "" : "s")}. Reminders were rescheduled."
                : "Your new week is ready. Reminders were rescheduled.");
        }
        catch (Exception ex)
        {
            Log.Error("respond-proposal failed", ex);
            if (ex is ApiException { Code: "conflict" } api)
            {
                ErrorTitle = "Your schedule changed since this was suggested";
                ErrorMessage = string.Join(" ", DetailErrors(api) is { Count: > 0 } list ? list : [api.Message])
                    + (Args.Adaptive ? " Ask for new suggestions from the Review page." : " Generate a new schedule to continue.");
                HasProposal = false;
                CanRegenerate = !Args.Adaptive;
            }
            else ShowError(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Capture(string name, Dictionary<string, object?> props) => analytics.Capture(name, props);

    private static IReadOnlyList<GuidelineItem> Guidelines(IReadOnlyList<string>? ids) =>
        GuidelineCatalog.Resolve(ids).Select(g => new GuidelineItem(g.Statement, g.Source)).ToList();

    private static Category ParseCategory(string s) => DbEnum.TryParse<Category>(s, out var c) ? c : Category.Game;

    private static string? Describe(ChangeBlock? b) => b is null ? null
        : $"{IsoWeekday.ToDayOfWeek(b.Weekday).ToString()[..3]} {TimeText(b.StartTime, b.DurationMin)} · {b.Title} ({b.Category})";

    public static string TimeText(string start, int duration)
    {
        var s = AnswersValidator.ParseHm(start) ?? 0;
        return $"{AnswersValidator.FormatHm(s)}-{AnswersValidator.FormatHm((s + duration) % 1440)}";
    }

    private static string Hours(int minutes) => minutes % 60 == 0 ? $"{minutes / 60} h" : ReviewMath.Duration(minutes);

    private static List<string> DetailErrors(ApiException ex) =>
        ex.Details is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Array
            ? e.EnumerateArray().Select(x => x.ToString()).ToList()
            : [];
}
