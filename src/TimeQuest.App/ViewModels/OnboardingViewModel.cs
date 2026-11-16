using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using TimeQuest.App.Services;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;
using Windows.UI.Notifications;

namespace TimeQuest.App.ViewModels;

/// <summary>First-run flow: you (role, avatar) → plan (template / blank, or create team) → breaks and reminders → device.</summary>
public sealed partial class OnboardingViewModel(
    IProfileService profiles, ITemplateService templates, ITeamService teams, AppState state, LocalSettings settings, IAnalytics analytics)
    : ObservableObject
{
    public const int StepCount = 4;

    public ObservableCollection<TemplateCard> Templates { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStep0), nameof(IsStep1), nameof(IsStep2), nameof(IsStep3), nameof(NextText), nameof(StepText))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial int Step { get; set; }

    [ObservableProperty] public partial string DisplayName { get; set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCoach), nameof(IsAthlete))]
    public partial int RoleIndex { get; set; }
    [ObservableProperty] public partial int AvatarBase { get; set; } = 1;
    [ObservableProperty] public partial TemplateCard? SelectedTemplate { get; set; }
    [ObservableProperty] public partial bool StartBlank { get; set; }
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
    public bool IsStep0 => Step == 0;
    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;
    public string NextText => Step == StepCount - 1 ? "Let's go" : "Next";
    public string StepText => $"Step {Step + 1} of {StepCount}";

    public event EventHandler? Finished;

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
    private void Back() => Step--;

    private bool CanGoBack() => Step > 0;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private async Task NextAsync()
    {
        Error = null;
        if (Step == 0 && string.IsNullOrWhiteSpace(DisplayName))
        {
            Error = "Pick a display name.";
            return;
        }
        if (Step == 1 && IsAthlete && SelectedTemplate is null && !StartBlank)
        {
            Error = "Pick a template or choose to start blank.";
            return;
        }
        if (Step < StepCount - 1)
        {
            Step++;
            return;
        }
        await FinishAsync();
    }

    private bool CanGoNext() => !IsBusy;

    private async Task FinishAsync()
    {
        IsBusy = true;
        try
        {
            var role = IsCoach ? UserRole.Coach : UserRole.Athlete;
            var profile = await profiles.UpdateProfileAsync(state.Profile! with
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

            if (IsAthlete && SelectedTemplate is { } t && !StartBlank)
            {
                var blocks = await templates.ApplyAsync(t.Info.Template.Id, replaceExisting: false);
                analytics.Capture(AnalyticsEvents.WeekPopulated, new Dictionary<string, object?> { ["source"] = "onboarding", ["template"] = t.Name, ["blocks"] = blocks.Count });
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
            Finished?.Invoke(this, EventArgs.Empty);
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
}
