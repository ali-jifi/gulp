using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TimeQuest.App.Data;
using TimeQuest.App.Services;
using TimeQuest.Core.Models;

namespace TimeQuest.App.ViewModels;

public sealed record GridCell(string Text, double Fill, string Tooltip);

public sealed record GridRow(TeamAthlete Athlete, IReadOnlyList<GridCell> Cells)
{
    public string Name => Athlete.DisplayName;
    public string Week => Athlete.WeekCompletionPct is { } p ? $"{p}%" : "-";
    public string Streak => $"{Athlete.StreakDays}d";
}

public sealed partial class TeamViewModel(ITeamService teams, AppState state, IAnalytics analytics) : ObservableObject
{
    public AppState State => state;
    public ObservableCollection<LeaderboardEntry> Leaderboard { get; } = [];
    public ObservableCollection<GridRow> Grid { get; } = [];
    public ObservableCollection<string> DayHeaders { get; } = [];
    public ObservableCollection<ScheduleBlock> MemberBlocks { get; } = [];

    [ObservableProperty] public partial TeamInfo? Team { get; set; }
    [ObservableProperty] public partial string InviteCodeInput { get; set; } = "";
    [ObservableProperty] public partial string TeamNameInput { get; set; } = "";
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial GridRow? SelectedAthlete { get; set; }

    public bool IsCoach => state.IsCoach;
    public bool HasTeam => Team is not null;
    public bool ShowJoin => !HasTeam && !IsCoach;
    public bool ShowCreate => !HasTeam && IsCoach;
    public bool ShowCoachTools => HasTeam && IsCoach;
    public string InviteCode => Team?.InviteCode ?? "";

    partial void OnTeamChanged(TeamInfo? value)
    {
        foreach (var p in new[] { nameof(HasTeam), nameof(ShowJoin), nameof(ShowCreate), nameof(ShowCoachTools), nameof(InviteCode) }) OnPropertyChanged(p);
    }

    partial void OnSelectedAthleteChanged(GridRow? value) => _ = LoadMemberBlocksAsync(value);

    public async Task LoadAsync()
    {
        IsBusy = true;
        Error = null;
        try
        {
            Team = await teams.GetMyTeamAsync();
            state.Team = Team;
            if (Team is null) return;
            if (IsCoach)
            {
                var week = await teams.GetTeamWeekAsync();
                analytics.Capture(AnalyticsEvents.TeamGridOpened, new Dictionary<string, object?> { ["athletes"] = week.Athletes.Count });
                Team = Team with { InviteCode = string.IsNullOrEmpty(Team.InviteCode) ? week.Team.InviteCode ?? "" : Team.InviteCode };
                DayHeaders.Clear();
                foreach (var d in week.Dates) DayHeaders.Add(DateOnly.Parse(d).ToString("ddd d"));
                Grid.Clear();
                foreach (var a in week.Athletes)
                    Grid.Add(new GridRow(a, a.Days.Select(d => new GridCell(
                        d.CompletionPct is { } p ? $"{p}%" : "-",
                        (d.CompletionPct ?? 0) / 100.0,
                        $"{d.Completed}/{d.Total} completed, {d.Skipped} skipped, {d.Missed} missed, {d.Scheduled} upcoming")).ToList()));
                SetLeaderboard(week.Leaderboard);
            }
            else
            {
                SetLeaderboard((await teams.GetLeaderboardAsync()).Entries);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Loading team failed", ex);
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task JoinAsync()
    {
        Error = Message = null;
        if (InviteCodeInput.Trim().Length != 6)
        {
            Error = "Invite codes are 6 characters.";
            return;
        }
        try
        {
            Team = await teams.JoinTeamAsync(InviteCodeInput);
            Message = $"Welcome to {Team.Name}!";
            await LoadAsync();
        }
        catch (ApiException ex) when (ex.Status == 404)
        {
            Error = "No team found with that code.";
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        Error = Message = null;
        if (string.IsNullOrWhiteSpace(TeamNameInput))
        {
            Error = "Give your team a name.";
            return;
        }
        try
        {
            Team = await teams.CreateTeamAsync(TeamNameInput);
            Message = $"Team created. Share invite code {Team.InviteCode} with your athletes.";
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    public async Task<bool> UpdateAssignedAsync(ScheduleBlock block, AssignedBlockChanges changes, bool applyToTeam)
    {
        Error = Message = null;
        try
        {
            var updated = await teams.UpdateAssignedBlockAsync(block.Id, changes, applyToTeam);
            Message = $"Updated {updated.Count} block(s). Future quests were regenerated; completed ones are unchanged.";
            await LoadMemberBlocksAsync(SelectedAthlete);
            return true;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            return false;
        }
    }

    private async Task LoadMemberBlocksAsync(GridRow? row)
    {
        MemberBlocks.Clear();
        if (row is null) return;
        try
        {
            foreach (var b in await teams.GetMemberAssignedBlocksAsync(row.Athlete.UserId)) MemberBlocks.Add(b);
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    public static string BlockSummary(int weekday, TimeOnly start, int durationMin) =>
        $"{IsoWeekday.ToDayOfWeek(weekday)} {start.ToString("HH:mm")}, {durationMin} min";

    private void SetLeaderboard(IEnumerable<LeaderboardEntry> entries)
    {
        Leaderboard.Clear();
        foreach (var e in entries) Leaderboard.Add(e);
    }
}
