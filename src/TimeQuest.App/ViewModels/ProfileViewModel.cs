using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using TimeQuest.App.Services;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.ViewModels;

public sealed record XpHistoryItem(string When, string What, string Amount);

public sealed record CosmeticItem(CosmeticSlot Slot, bool Unlocked)
{
    public string Text => $"{Slot} - {(Unlocked ? "unlocked" : $"unlocks at level {Leveling.UnlockLevel(Slot)}")}";
    public double Opacity => Unlocked ? 1 : 0.45;
}

public sealed partial class ProfileViewModel(IProfileService profiles, AppState state, LocalSettings settings, ReminderService reminders) : ObservableObject
{
    public AppState State => state;
    public ObservableCollection<XpHistoryItem> History { get; } = [];
    public ObservableCollection<CosmeticItem> Cosmetics { get; } = [];

    [ObservableProperty] public partial string DisplayName { get; set; } = "";
    [ObservableProperty] public partial int AvatarBase { get; set; } = 1;
    [ObservableProperty] public partial double BreakEveryMin { get; set; } = Defaults.BreakEveryMin;
    [ObservableProperty] public partial double BreakLenMin { get; set; } = Defaults.BreakLenMin;
    [ObservableProperty] public partial double DailyScreenCapMin { get; set; } = Defaults.DailyScreenCapMin;
    [ObservableProperty] public partial double ReminderLeadMin { get; set; } = Defaults.ReminderLeadMin;
    [ObservableProperty] public partial string TimeZone { get; set; } = "UTC";
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial string LevelSummary { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool IsBusy { get; set; }

    public bool CloseToTray
    {
        get => settings.CloseToTray;
        set { settings.CloseToTray = value; settings.Save(); }
    }

    /// <summary>0 = Light, 1 = Dark; saved locally and applied immediately.</summary>
    public int AppearanceIndex
    {
        get => settings.DarkMode ? 1 : 0;
        set
        {
            settings.DarkMode = value == 1;
            settings.Save();
            Themes.LunaTheme.Apply(settings.DarkMode);
        }
    }

    public bool LaunchAtStartup
    {
        get => StartupRegistration.IsEnabled();
        set { settings.LaunchAtStartup = value; settings.Save(); StartupRegistration.Set(value); }
    }

    public bool NotificationsEnabled
    {
        get => settings.NotificationsEnabled;
        set
        {
            settings.NotificationsEnabled = value;
            settings.Save();
            if (value) WeakReferenceMessenger.Default.Send(new ScheduleChangedMessage(Remote: false));
            else reminders.ClearToasts();
        }
    }

    public async Task LoadAsync()
    {
        var p = state.Profile;
        if (p is not null)
        {
            DisplayName = p.DisplayName;
            AvatarBase = p.AvatarBase;
            BreakEveryMin = p.BreakEveryMin;
            BreakLenMin = p.BreakLenMin;
            DailyScreenCapMin = p.DailyScreenCapMin;
            ReminderLeadMin = p.ReminderLeadMin;
            TimeZone = p.TimeZone;
        }
        try
        {
            await state.RefreshStatsAsync();
            var zone = state.TimeZone;
            History.Clear();
            foreach (var e in await profiles.GetXpHistoryAsync())
                History.Add(new XpHistoryItem(TimeZones.ToLocal(e.CreatedAt, zone).ToString("ddd d MMM HH:mm"), Describe(e.Kind), $"+{e.Amount}"));
        }
        catch (Exception ex)
        {
            Log.Error("Loading profile page failed", ex);
            Error = ex.Message;
        }
        var progress = state.Progress;
        LevelSummary = $"Level {progress.Level} · {state.Stats.TotalXp} XP total · {progress.XpToNextLevel} XP to level {progress.Level + 1} · {state.Stats.WeeklyXp} XP this week";
        Cosmetics.Clear();
        foreach (var slot in Enum.GetValues<CosmeticSlot>()) Cosmetics.Add(new CosmeticItem(slot, Leveling.IsUnlocked(slot, progress.Level)));
    }

    [RelayCommand]
    private void UseLocalTimeZone() => TimeZone = TimeZones.LocalIanaId();

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (state.Profile is null) return;
        Error = Message = null;
        if (string.IsNullOrWhiteSpace(DisplayName))
        {
            Error = "Display name can't be empty.";
            return;
        }
        IsBusy = true;
        try
        {
            var updated = await profiles.UpdateProfileAsync(state.Profile with
            {
                DisplayName = DisplayName.Trim(),
                AvatarBase = Math.Clamp(AvatarBase, 1, 6),
                BreakEveryMin = (int)Math.Clamp(BreakEveryMin, 30, 120),
                BreakLenMin = (int)Math.Clamp(BreakLenMin, 1, 30),
                DailyScreenCapMin = (int)Math.Clamp(DailyScreenCapMin, 30, 1440),
                ReminderLeadMin = (int)Math.Clamp(ReminderLeadMin, 0, 60),
                TimeZone = TimeZone,
            });
            state.SetProfile(updated);
            WeakReferenceMessenger.Default.Send(new ScheduleChangedMessage(Remote: false));
            Message = "Saved. Reminders were rescheduled.";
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

    private bool CanSave() => !IsBusy;

    private static string Describe(XpKind kind) => kind switch
    {
        XpKind.Quest => "Quest completed",
        XpKind.BalanceBonus => "Balance bonus",
        XpKind.StreakBonus => "Streak bonus",
        XpKind.Break => "Break taken",
        _ => kind.ToString(),
    };
}
