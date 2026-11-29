using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using TimeQuest.App.Data;
using TimeQuest.App.Services;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;
using Windows.UI.Notifications;

namespace TimeQuest.App.ViewModels;

public enum PlanChoice { Ai, Template, Blank }

/// <summary>
/// First-run flow: you (role, avatar) → plan (AI questionnaire / template / blank, or create team) → [questionnaire pages]
/// → breaks and reminders → device. With the questionnaire, finishing opens the AI proposal review.
/// </summary>
public sealed partial class OnboardingViewModel(
    IProfileService profiles, ITemplateService templates, ITeamService teams, ISocialService social, AppState state, LocalSettings settings, IAnalytics analytics)
    : ObservableObject
{
    private const string You = "you", Plan = "plan", Breaks = "breaks", Device = "device";
    private static readonly string[] QuestionSteps = ["q0", "q1", "q2", "q3"];

    public ObservableCollection<TemplateCard> Templates { get; } = [];
    public QuestionnaireViewModel Questionnaire { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepKey), nameof(IsYouStep), nameof(IsPlanStep), nameof(IsBreaksStep), nameof(IsDeviceStep),
        nameof(QuestionSection), nameof(NextText), nameof(StepText))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial int Step { get; set; }

    [ObservableProperty] public partial string DisplayName { get; set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCoach), nameof(IsAthlete), nameof(BlankText))]
    public partial int RoleIndex { get; set; }
    [ObservableProperty] public partial int AvatarBase { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseAi), nameof(UseTemplate), nameof(StepText), nameof(NextText))]
    public partial int PlanIndex { get; set; }

    [ObservableProperty] public partial TemplateCard? SelectedTemplate { get; set; }
    [ObservableProperty] public partial string TeamName { get; set; } = "";
    [ObservableProperty] public partial double BreakEveryMin { get; set; } = Defaults.BreakEveryMin;
    [ObservableProperty] public partial double BreakLenMin { get; set; } = Defaults.BreakLenMin;
    [ObservableProperty] public partial double ReminderLeadMin { get; set; } = Defaults.ReminderLeadMin;
    [ObservableProperty] public partial double DailyScreenCapMin { get; set; } = Defaults.DailyScreenCapMin;
    [ObservableProperty] public partial bool LaunchAtStartup { get; set; }
    [ObservableProperty] public partial bool CloseToTray { get; set; } = true;
    [ObservableProperty] public partial bool NotificationsEnabled { get; set; } = true;
    [ObservableProperty] public partial string NotificationStatus { get; set; } = "";
    [ObservableProperty] public partial string? Error { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    public partial bool IsBusy { get; set; }

    public string TimeZone { get; } = TimeZones.LocalIanaId();
    public bool IsCoach => RoleIndex == 1;
    public bool IsAthlete => RoleIndex == 0;
    public PlanChoice Choice => (PlanChoice)Math.Clamp(PlanIndex, 0, 2);
    public bool UseAi => Choice == PlanChoice.Ai;
    public bool UseTemplate => Choice == PlanChoice.Template;
    public string BlankText => IsCoach ? "No personal schedule for now (coach only)" : "Start blank - I'll add my own blocks";
    public bool IsOffline => state.IsOffline;

    private IReadOnlyList<string> Steps => UseAi ? [You, Plan, .. QuestionSteps, Breaks, Device] : [You, Plan, Breaks, Device];
    public string StepKey => Steps[Math.Clamp(Step, 0, Steps.Count - 1)];
    public bool IsYouStep => StepKey == You;
    public bool IsPlanStep => StepKey == Plan;
    public bool IsBreaksStep => StepKey == Breaks;
    public bool IsDeviceStep => StepKey == Device;
    /// <summary>Questionnaire page for the current step, or -2 (hidden).</summary>
    public int QuestionSection => Array.IndexOf(QuestionSteps, StepKey) is var i and >= 0 ? i : -2;
    public string NextText => Step < Steps.Count - 1 ? "Next" : UseAi ? "Build my schedule" : "Let's go";
    public string StepText => $"Step {Step + 1} of {Steps.Count}";

    /// <summary>Raised when done; the argument is the shell route to open (null = week view).</summary>
    public event EventHandler<object?>? Finished;

    partial void OnRoleIndexChanged(int value)
    {
        // Coaches may keep a personal schedule (spec), but most won't: default them to "none".
        PlanIndex = value == 1 ? (int)PlanChoice.Blank : (int)PlanChoice.Ai;
    }

    public async Task LoadAsync()
    {
        var p = state.Profile;
        if (p is not null)
        {
            DisplayName = p.DisplayName;
            RoleIndex = p.Role == UserRole.Coach ? 1 : 0;
            AvatarBase = p.AvatarBase;
            BreakEveryMin = p.BreakEveryMin;
            BreakLenMin = p.BreakLenMin;
            ReminderLeadMin = p.ReminderLeadMin;
            DailyScreenCapMin = p.DailyScreenCapMin;
        }
        PlanIndex = IsCoach ? (int)PlanChoice.Blank : (int)PlanChoice.Ai;
        CheckNotifications();
        try
        {
            foreach (var t in await templates.GetTemplatesAsync()) Templates.Add(new TemplateCard(t, false));
        }
        catch (Exception ex)
        {
            Log.Error("Loading templates for onboarding failed", ex);
        }
    }

    [RelayCommand]
    private void CheckNotifications()
    {
        NotificationStatus = ReminderService.NotificationSetting() switch
        {
            NotificationSetting.Enabled => "Windows notifications are allowed for TimeQuest.",
            NotificationSetting.DisabledForUser => "Notifications are turned off in Windows Settings > System > Notifications.",
            NotificationSetting.DisabledByGroupPolicy => "Notifications are disabled by your organization's policy.",
            _ => "Notifications are off for TimeQuest. Turn them on in Windows Settings > System > Notifications.",
        };
    }

    [RelayCommand]
    private void SendTest()
    {
        try
        {
            ReminderService.ShowTest();
        }
        catch (Exception ex)
        {
            Log.Error("Test toast failed", ex);
            NotificationStatus = "Couldn't show a notification: " + ex.Message;
        }
        CheckNotifications();
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back()
    {
        Error = null;
        Step--;
    }

    private bool CanGoBack() => Step > 0;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private async Task NextAsync()
    {
        Error = StepProblem();
        if (Error is not null) return;
        if (Step < Steps.Count - 1)
        {
            Step++;
            return;
        }
        await FinishAsync();
    }

    private bool CanGoNext() => !IsBusy;

    private string? StepProblem()
    {
        switch (StepKey)
        {
            case You when string.IsNullOrWhiteSpace(DisplayName):
                return "Pick a display name.";
            case Plan when UseTemplate && SelectedTemplate is null:
                return "Pick a template, or choose another option.";
            case Plan when UseAi && state.IsOffline:
                return "You're offline. Building a schedule needs a connection; pick a template or start blank for now.";
            case "q0":
                return Questionnaire.FirstPageProblem();
            case "q3":
                var errors = Questionnaire.Validate();
                return errors.Count == 0 ? null : string.Join(" ", errors);
            default:
                return null;
        }
    }

    private async Task FinishAsync()
    {
        IsBusy = true;
        try
        {
            var role = IsCoach ? UserRole.Coach : UserRole.Athlete;
            // The account role can only change through team-action (allowed while on no team and owning none).
            if (role != state.Profile!.Role)
            {
                try
                {
                    await social.TeamActionAsync(new { action = "set_account_role", role = DbEnum.ToDb(role) });
                }
                catch (ApiException ex) when (ex.Status == 409)
                {
                    Error = "You can't switch between athlete and coach while you're on or own a team.";
                    return;
                }
                catch (Exception ex) when (SocialErrors.IsUnavailable(ex))
                {
                    Error = "Changing your role isn't available on the server yet. Keep your current role for now and try again later.";
                    return;
                }
            }
            // The profile (incl. the screen-time cap the AI must respect) is saved before generating.
            var profile = await profiles.UpdateProfileAsync(state.Profile with
            {
                DisplayName = DisplayName.Trim(),
                Role = role,
                AvatarBase = AvatarBase,
                TimeZone = TimeZone,
                BreakEveryMin = (int)BreakEveryMin,
                BreakLenMin = (int)BreakLenMin,
                ReminderLeadMin = (int)ReminderLeadMin,
                DailyScreenCapMin = (int)DailyScreenCapMin,
            });
            state.SetProfile(profile);
            analytics.Identify(profile.Id, profile.Role);

            object? route = null;
            if (UseTemplate && SelectedTemplate is { } t)
            {
                var blocks = await templates.ApplyAsync(t.Info.Template.Id, replaceExisting: false);
                analytics.Capture(AnalyticsEvents.WeekPopulated, new Dictionary<string, object?> { ["source"] = "onboarding", ["template"] = t.Name, ["blocks"] = blocks.Count });
            }
            else if (UseAi)
            {
                var answers = Questionnaire.Build();
                analytics.Capture(AnalyticsEvents.QuestionnaireCompleted, QuestionnaireProps(answers, "onboarding"));
                route = new ShellRoute(typeof(Views.ProposalPage), ProposalArgs.Initial(answers, "onboarding"));
            }
            if (IsCoach && !string.IsNullOrWhiteSpace(TeamName) && state.Team is null)
                state.Team = await teams.CreateTeamAsync(TeamName);

            settings.CloseToTray = CloseToTray;
            settings.NotificationsEnabled = NotificationsEnabled;
            settings.LaunchAtStartup = LaunchAtStartup;
            settings.OnboardedUsers.Add(profile.Id.ToString());
            settings.Save();
            StartupRegistration.Set(LaunchAtStartup);
            WeakReferenceMessenger.Default.Send(new ScheduleChangedMessage(Remote: false));
            Finished?.Invoke(this, route);
        }
        catch (Exception ex)
        {
            Log.Error("Finishing onboarding failed", ex);
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Analytics properties for questionnaire_completed (no free text).</summary>
    public static Dictionary<string, object?> QuestionnaireProps(OnboardingAnswers a, string source) => new()
    {
        ["source"] = source,
        ["competitive_level"] = a.CompetitiveLevel,
        ["weekly_minutes"] = a.AvailableMinutesPerDay.Sum(),
        ["busy_windows"] = a.BusyWindows.Count,
        ["has_event"] = a.UpcomingEventDate is not null,
    };
}
