using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TimeQuest.App.Data;
using TimeQuest.App.Services;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.ViewModels;

public sealed record GridCell(string Text, double Fill, string Tooltip);

public sealed record GridRow(TeamAthlete Athlete, IReadOnlyList<GridCell> Cells)
{
    public string Name => Athlete.DisplayName;
    public string Week => Athlete.WeekCompletionPct is { } p ? $"{p}%" : "-";
    public string Streak => $"{Athlete.StreakDays}d";
}

/// <summary>Leaderboard row, team-challenge standing or podium place.</summary>
public sealed record RankItem(int Rank, PlayerCard Player, string ScoreText, string? Detail = null)
{
    public string RankText => $"{Rank}.";
}

public sealed record AnnouncementItem(Announcement Announcement, string WhenText)
{
    public PlayerCard Author => Announcement.Author;
    public string Body => Announcement.Body;
    public bool CanDelete => Announcement.CanDelete;
}

public sealed record ChallengeItem(H2HChallenge Challenge, Guid Me)
{
    private bool IAmChallenger => Challenge.Challenger.UserId == Me;
    public PlayerCard Other => IAmChallenger ? Challenge.Opponent : Challenge.Challenger;
    public string MetricText => SocialText.MetricLabel(Challenge.Metric);
    public string WeekText => DateOnly.TryParse(Challenge.WeekStart, CultureInfo.InvariantCulture, out var d) ? $"Week of {d:MMM d}" : "";
    public string ScoreText =>
        $"You {SocialText.MetricScore(Challenge.Metric, IAmChallenger ? Challenge.ChallengerScore : Challenge.OpponentScore)}"
        + $"  vs  {SocialText.MetricScore(Challenge.Metric, IAmChallenger ? Challenge.OpponentScore : Challenge.ChallengerScore)}";
    public bool CanAccept => Challenge.CanAccept;
    public bool CanCancel => Challenge.CanCancel;
    public string StatusText => Challenge.Status switch
    {
        "pending" => CanAccept ? $"{Other.DisplayName} challenged you" : $"Waiting for {Other.DisplayName} to accept",
        "active" => "Live",
        "completed" => Challenge.WinnerId is null ? $"Tie (+{CoinRules.ChallengeTie} coins)"
            : Challenge.WinnerId == Me ? $"Won (+{CoinRules.ChallengeWin} coins)" : "Lost",
        var s => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s),
    };
}

/// <summary>A team member; CanManage = the viewer is the owner (remove, set role).</summary>
public sealed record RosterItem(PlayerCard Card, string JoinedText, bool CanManage);

/// <summary>
/// Team page: join/create for players without a team; otherwise the team hub (overview, leaderboards, challenges, roster)
/// plus the completion grid for the owner and assistants. Offline it shows the last synced hub read-only.
/// </summary>
public sealed partial class TeamViewModel(
    ITeamService teams, ISocialService social, AppState state, IAnalytics analytics, RealtimeSync realtime, SupabaseProvider supabase)
    : ObservableObject
{
    private readonly List<RankItem> _legacyXp = [];

    public const string OverviewTab = "overview", GridTab = "grid", BoardsTab = "boards", ChallengesTab = "challenges", RosterTab = "roster";

    public AppState State => state;
    public ObservableCollection<GridRow> Grid { get; } = [];
    public ObservableCollection<string> DayHeaders { get; } = [];
    public ObservableCollection<ScheduleBlock> MemberBlocks { get; } = [];
    public ObservableCollection<string> Notices { get; } = [];
    public ObservableCollection<AnnouncementItem> Announcements { get; } = [];
    public ObservableCollection<RankItem> Standings { get; } = [];
    public ObservableCollection<RankItem> BoardRows { get; } = [];
    public ObservableCollection<RankItem> Podium { get; } = [];
    public ObservableCollection<ChallengeItem> Incoming { get; } = [];
    public ObservableCollection<ChallengeItem> Outgoing { get; } = [];
    public ObservableCollection<ChallengeItem> Active { get; } = [];
    public ObservableCollection<ChallengeItem> History { get; } = [];
    public ObservableCollection<RosterItem> Roster { get; } = [];
    public IReadOnlyList<string> TeamChallengeLabels { get; } = SocialText.TeamChallenges.Select(c => c.Label).ToList();

    [ObservableProperty] public partial TeamInfo? Team { get; set; }
    [ObservableProperty] public partial TeamHubResponse? Hub { get; set; }
    /// <summary>Why hub features are limited (offline, or the server doesn't have them yet).</summary>
    [ObservableProperty] public partial string? HubNote { get; set; }
    [ObservableProperty] public partial string InviteCodeInput { get; set; } = "";
    [ObservableProperty] public partial string TeamNameInput { get; set; } = "";
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial GridRow? SelectedAthlete { get; set; }
    [ObservableProperty] public partial string Tab { get; set; } = OverviewTab;
    [ObservableProperty] public partial string Board { get; set; } = "xp";
    [ObservableProperty] public partial string AnnouncementInput { get; set; } = "";
    [ObservableProperty] public partial int GoalKindIndex { get; set; }
    [ObservableProperty] public partial double GoalTargetInput { get; set; } = 2000;
    [ObservableProperty] public partial int TeamChallengeIndex { get; set; } = -1;

    public bool IsCoach => state.IsCoach;
    public bool HasTeam => Team is not null;
    public bool ShowJoin => !HasTeam && !IsCoach;
    public bool ShowCreate => !HasTeam && IsCoach;
    public bool HasHub => Hub is not null;
    public Guid Me => state.Profile?.Id ?? Guid.Empty;

    /// <summary>The server's team role, else Owner for the coach who owns the team (hub unavailable).</summary>
    public TeamRole? MyRole => DbEnum.TryParse<TeamRole>(Hub?.MyTeamRole, out var r) ? r : Team?.IsCoach == true ? TeamRole.Owner : HasTeam ? TeamRole.Member : null;
    private bool Can(TeamPermission p) => MyRole is { } r && TeamPermissions.Can(r, p);
    /// <summary>Actions need the hub and a connection.</summary>
    public bool CanAct => HasHub && !state.IsOffline;
    public bool IsOwner => MyRole == TeamRole.Owner;
    public bool ShowCompletionGrid => HasTeam && Can(TeamPermission.ViewCompletionGrid);
    public bool CanSetGoal => CanAct && Can(TeamPermission.SetGoal) && Hub?.Goal?.AchievedAt is null;
    public bool CanPost => CanAct && Can(TeamPermission.PostAnnouncement);
    public bool CanChangeTeamChallenge => CanAct && Hub?.TeamChallenge?.CanChange == true && Can(TeamPermission.SetTeamChallenge);
    public bool CanManageRoster => CanAct && Can(TeamPermission.RemoveMember);
    public bool CanLeave => CanAct && Can(TeamPermission.Leave);
    public bool CanChallenge => CanAct && MyRole is not TeamRole.Owner && Opponents.Count > 0;
    public IReadOnlyList<PlayerCard> Opponents => Hub?.Members?.Where(m => m.UserId != Me).ToList() ?? [];

    public bool IsOverviewTab => Tab == OverviewTab || (Tab == GridTab && !ShowCompletionGrid);
    public bool IsGridTab => Tab == GridTab && ShowCompletionGrid;
    public bool IsBoardsTab => Tab == BoardsTab;
    public bool IsChallengesTab => Tab == ChallengesTab;
    public bool IsRosterTab => Tab == RosterTab;
    public bool NoAnnouncements => Announcements.Count == 0;
    public bool NoStandings => Standings.Count == 0;
    public bool NoBoardRows => BoardRows.Count == 0;
    public bool NoPodium => Podium.Count == 0;
    public bool HasIncoming => Incoming.Count > 0;
    public bool HasOutgoing => Outgoing.Count > 0;
    public bool HasActive => Active.Count > 0;
    public bool HasHistory => History.Count > 0;
    public bool NoChallenges => !HasIncoming && !HasOutgoing && !HasActive && !HasHistory;

    public string InviteCode => Hub?.Team.InviteCode ?? Team?.InviteCode ?? "";
    public string WeekText => DateOnly.TryParse(Hub?.WeekStart, CultureInfo.InvariantCulture, out var d) ? $"Week of {d:MMM d}" : "This week";
    public string AnnouncementCount => $"{AnnouncementInput.Trim().Length}/{SocialValidation.AnnouncementMaxLength}";
    public PlayerCard? OwnerCard => Hub?.Owner;

    public bool HasGoal => Hub?.Goal is not null;
    public string GoalText => Hub?.Goal is not { } g ? "No team goal this week yet."
        : g.Kind == "avg_completion" ? $"Average completion: {g.Progress}% of {g.Target}%" : $"Team XP: {g.Progress:N0} of {g.Target:N0} XP";
    public double GoalPercent => Hub?.Goal is { Target: > 0 } g ? Math.Clamp(100.0 * g.Progress / g.Target, 0, 100) : 0;
    public string? GoalAchievedText => Hub?.Goal?.AchievedAt is { } at
        ? $"Goal reached {TimeZones.ToLocal(at, state.TimeZone):ddd MMM d}! Everyone on the team got +{CoinRules.TeamGoal} coins." : null;

    public string TeamChallengeTitle => Hub?.TeamChallenge?.Label ?? "No team challenge yet.";
    public string TeamChallengeSetBy => Hub?.TeamChallenge is not { } c ? ""
        : c.SetBy is { } p ? $"Picked by {p.DisplayName}. Top scorer(s) with a score above 0 get +{CoinRules.TeamChallengeWin} coins after the week."
        : $"Picked automatically. Top scorer(s) with a score above 0 get +{CoinRules.TeamChallengeWin} coins after the week.";

    partial void OnTeamChanged(TeamInfo? value) => OnPropertyChanged(string.Empty);
    partial void OnHubChanged(TeamHubResponse? value) => OnPropertyChanged(string.Empty);
    partial void OnAnnouncementInputChanged(string value) => OnPropertyChanged(nameof(AnnouncementCount));
    partial void OnTabChanged(string value) => OnPropertyChanged(string.Empty);
    partial void OnBoardChanged(string value)
    {
        FillBoard();
        OnPropertyChanged(nameof(NoBoardRows));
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
            if (Team is null)
            {
                Hub = null;
                await realtime.SyncTeamAsync(null);
                return;
            }
            await LoadHubAsync();
            if (ShowCompletionGrid) await LoadGridAsync();
            await realtime.SyncTeamAsync(Team?.Id);
        }
        catch (Exception ex)
        {
            Log.Error("Loading team failed", ex);
            Error = SocialErrors.Friendly(ex);
        }
        finally
        {
            state.IsOffline = supabase.IsOffline;
            OnPropertyChanged(string.Empty);
            IsBusy = false;
        }
    }

    private async Task LoadHubAsync()
    {
        HubNote = null;
        TeamHubResponse? hub = null;
        try
        {
            hub = await social.GetTeamHubAsync();
        }
        catch (Exception ex) when (SocialErrors.IsUnavailable(ex))
        {
            HubNote = "Goals, announcements, challenges and roles aren't available on the server yet. Showing the weekly XP leaderboard.";
            await LoadLegacyLeaderboardAsync();
        }
        if (supabase.IsOffline)
            HubNote = hub is null ? "You're offline and this team hasn't been synced on this device yet." : "You're offline. Showing the last synced team data; actions are disabled.";
        else if (hub is null && HubNote is null)
        {
            // The server says we're no longer on this team (removed, or the team was left on another device).
            Team = null;
            state.Team = null;
            return;
        }
        Hub = hub;
        if (hub is not null) Apply(hub);
    }

    private void Apply(TeamHubResponse hub)
    {
        Notices.Clear();
        foreach (var n in hub.Notices ?? []) Notices.Add(n);

        var zone = state.TimeZone;
        Announcements.Clear();
        foreach (var a in (hub.Announcements ?? []).OrderByDescending(a => a.CreatedAt))
            Announcements.Add(new AnnouncementItem(a, TimeZones.ToLocal(a.CreatedAt, zone).ToString("ddd MMM d, HH:mm")));

        if (hub.Goal is { } g)
        {
            GoalKindIndex = g.Kind == "avg_completion" ? 1 : 0;
            GoalTargetInput = g.Target;
        }

        Standings.Clear();
        if (hub.TeamChallenge is { } tc)
        {
            foreach (var s in tc.Standings ?? []) Standings.Add(new RankItem(s.Rank, s.Player, SocialText.TeamChallengeScore(tc.Kind, s.Score)));
            TeamChallengeIndex = DbEnum.TryParse<TeamChallengeKind>(tc.Kind, out var k) ? Array.FindIndex(SocialText.TeamChallenges, c => c.Kind == k) : -1;
        }

        Podium.Clear();
        foreach (var p in hub.LastWeekPodium ?? []) Podium.Add(new RankItem(p.Rank, p.Player, SocialText.BoardScore("xp", p.Score)));
        FillBoard();

        Incoming.Clear();
        Outgoing.Clear();
        Active.Clear();
        History.Clear();
        foreach (var c in hub.Challenges ?? [])
        {
            var item = new ChallengeItem(c, Me);
            (c.Status switch
            {
                "pending" => c.CanAccept ? Incoming : Outgoing,
                "active" => Active,
                _ => History,
            }).Add(item);
        }

        Roster.Clear();
        foreach (var m in (hub.Members ?? []).OrderBy(m => m.Role switch { TeamRole.Captain => 0, TeamRole.Assistant => 1, _ => 2 }).ThenBy(m => m.DisplayName))
            Roster.Add(new RosterItem(m, m.JoinedAt is { } j ? $"Joined {TimeZones.ToLocal(j, zone):MMM d, yyyy}" : "", CanManageRoster));
    }

    private void FillBoard()
    {
        BoardRows.Clear();
        if (Hub is null && Board == "xp") foreach (var r in _legacyXp) BoardRows.Add(r);
        if (Hub?.Leaderboards is not { } boards || !boards.TryGetValue(Board, out var rows)) return;
        foreach (var r in rows ?? [])
            BoardRows.Add(new RankItem(r.Rank, r.Player, SocialText.BoardScore(Board, r.Score), r.StreakDays is { } d ? $"{d}d streak" : null));
    }

    /// <summary>Older servers: the weekly XP leaderboard from the leaderboard function.</summary>
    private async Task LoadLegacyLeaderboardAsync()
    {
        _legacyXp.Clear();
        try
        {
            foreach (var e in (await teams.GetLeaderboardAsync()).Entries)
                _legacyXp.Add(new RankItem(e.Rank, e.PlayerCard, SocialText.BoardScore("xp", e.WeeklyXp), $"{e.StreakDays}d streak"));
        }
        catch (Exception ex)
        {
            Log.Error("Loading leaderboard failed", ex);
        }
        FillBoard();
    }

    private async Task LoadGridAsync()
    {
        try
        {
            var week = await teams.GetTeamWeekAsync();
            analytics.Capture(AnalyticsEvents.TeamGridOpened, new Dictionary<string, object?> { ["athletes"] = week.Athletes.Count });
            DayHeaders.Clear();
            foreach (var d in week.Dates) DayHeaders.Add(DateOnly.Parse(d, CultureInfo.InvariantCulture).ToString("ddd d"));
            Grid.Clear();
            foreach (var a in week.Athletes)
                Grid.Add(new GridRow(a, a.Days.Select(d => new GridCell(
                    d.CompletionPct is { } p ? $"{p}%" : "-",
                    (d.CompletionPct ?? 0) / 100.0,
                    $"{d.Completed}/{d.Total} completed, {d.Skipped} skipped, {d.Missed} missed, {d.Scheduled} upcoming")).ToList()));
        }
        catch (Exception ex)
        {
            Log.Error("Loading team grid failed", ex);
            Error = "Couldn't load the completion grid: " + SocialErrors.Friendly(ex);
        }
    }

    // ---------- Team actions (team-action) ----------

    /// <summary>Runs a team-action, then reloads the hub. Returns null (and sets Error) on failure.</summary>
    private async Task<TeamActionResponse?> ActAsync(object body, string? success)
    {
        Error = Message = null;
        IsBusy = true;
        try
        {
            var res = await social.TeamActionAsync(body);
            Message = success;
            await LoadAsync();
            return res;
        }
        catch (Exception ex)
        {
            Log.Error("team-action failed", ex);
            Error = SocialErrors.Friendly(ex);
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task PostAnnouncementAsync()
    {
        if (SocialValidation.Announcement(AnnouncementInput) is { } problem)
        {
            Error = problem;
            return;
        }
        if (await ActAsync(new { action = "post_announcement", body = AnnouncementInput.Trim() }, "Announcement posted.") is not null)
            AnnouncementInput = "";
    }

    public Task DeleteAnnouncementAsync(AnnouncementItem item) =>
        ActAsync(new { action = "delete_announcement", announcement_id = item.Announcement.Id }, "Announcement deleted.");

    [RelayCommand]
    private async Task SetGoalAsync()
    {
        var kind = GoalKindIndex == 1 ? GoalKind.AvgCompletion : GoalKind.TeamXp;
        var target = double.IsNaN(GoalTargetInput) ? 0 : (int)GoalTargetInput;
        if (SocialValidation.GoalTarget(kind, target) is { } problem)
        {
            Error = problem;
            return;
        }
        await ActAsync(new { action = "set_goal", kind = DbEnum.ToDb(kind), target }, "Team goal set for this week.");
    }

    [RelayCommand]
    private async Task SetTeamChallengeAsync()
    {
        if (TeamChallengeIndex < 0) return;
        var kind = SocialText.TeamChallenges[TeamChallengeIndex].Kind;
        await ActAsync(new { action = "set_team_challenge", kind = DbEnum.ToDb(kind) }, "Team challenge changed.");
    }

    public Task CreateChallengeAsync(Guid opponentId, ChallengeMetric metric) =>
        ActAsync(new { action = "challenge_create", opponent_id = opponentId, metric = DbEnum.ToDb(metric) }, "Challenge sent.");

    public Task RespondAsync(ChallengeItem item, bool accept) =>
        ActAsync(new { action = "challenge_respond", challenge_id = item.Challenge.Id, accept }, accept ? "Challenge accepted. Game on!" : "Challenge declined.");

    public Task CancelChallengeAsync(ChallengeItem item) =>
        ActAsync(new { action = "challenge_cancel", challenge_id = item.Challenge.Id }, "Challenge cancelled.");

    public Task RemoveMemberAsync(RosterItem item) =>
        ActAsync(new { action = "remove_member", user_id = item.Card.UserId }, $"{item.Card.DisplayName} was removed from the team.");

    public Task SetRoleAsync(RosterItem item, TeamRole role) =>
        ActAsync(new { action = "set_team_role", user_id = item.Card.UserId, team_role = DbEnum.ToDb(role) }, $"{item.Card.DisplayName} is now {role.ToString().ToLowerInvariant()}.");

    public Task RegenerateCodeAsync() => ActAsync(new { action = "regenerate_code" }, "New invite code created. The old one no longer works.");

    public async Task LeaveAsync()
    {
        var name = Team?.Name ?? "the team";
        await ActAsync(new { action = "leave" }, $"You left {name}.");
    }

    // ---------- Join / create (players without a team) ----------

    [RelayCommand]
    private async Task JoinAsync()
    {
        Error = Message = null;
        // Pasted codes often carry spaces or a dash ("K7Q-P2M").
        var code = new string(InviteCodeInput.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (code.Length != 6)
        {
            Error = "Invite codes are 6 letters or numbers.";
            return;
        }
        try
        {
            Team = await teams.JoinTeamAsync(code);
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

    // ---------- Coach grid: assigned blocks ----------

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
}
