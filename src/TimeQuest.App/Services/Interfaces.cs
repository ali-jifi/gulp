using TimeQuest.App.Data;
using TimeQuest.Core.Models;

namespace TimeQuest.App.Services;

public enum StartupAuthState { NotConfigured, SignedOut, SignedIn }

public interface IAuthService
{
    Guid? UserId { get; }
    bool IsOffline { get; }
    /// <summary>Loads the stored session and refreshes it. Falls back to offline mode with the cached user.</summary>
    Task<StartupAuthState> InitializeAsync();
    /// <summary>Returns false when the project requires email confirmation before the first sign-in.</summary>
    Task<bool> SignUpAsync(string email, string password, string displayName, UserRole role, string timeZone, int avatarBase);
    Task SignInAsync(string email, string password);
    /// <summary>Returns true when this sign-in created the account (for signup analytics).</summary>
    Task<bool> SignInWithDiscordAsync(CancellationToken cancellationToken);
    /// <summary>Offline mode: retries the stored session; true when back online.</summary>
    Task<bool> TryReconnectAsync();
    Task SignOutAsync();
}

public interface IProfileService
{
    Task<Profile> GetProfileAsync();
    Task<Profile> UpdateProfileAsync(Profile profile);
    Task<Stats> GetStatsAsync();
    /// <summary>The user's player card from the last my-stats / cosmetics read (null before the server sends cards).</summary>
    PlayerCard? CachedCard();
    Task<IReadOnlyList<XpEvent>> GetXpHistoryAsync(int limit = 50);
}

public interface IScheduleService
{
    Task<IReadOnlyList<ScheduleBlock>> GetBlocksAsync();
    Task<ScheduleBlock> CreateBlockAsync(ScheduleBlock draft);
    Task<ScheduleBlock> UpdateBlockAsync(ScheduleBlock block);
    Task DeleteBlockAsync(Guid blockId);
}

public interface IQuestService
{
    /// <summary>The user's quests starting in [from, to). Offline: from the cache.</summary>
    Task<IReadOnlyList<QuestInstance>> GetQuestsAsync(DateTimeOffset from, DateTimeOffset to);
    Task<QuestInstance?> GetQuestAsync(Guid questId);
    Task<CompleteQuestResponse> CompleteAsync(Guid questId);
    Task<QuestInstance> SkipAsync(Guid questId, SkipReason reason);
    Task<AckBreakResponse> AckBreakAsync(Guid questId);
}

public sealed record TeamInfo(Guid Id, string Name, Guid CoachId, string InviteCode, bool IsCoach);

public sealed record TeamMemberInfo(Guid UserId, string DisplayName, int AvatarBase, bool IsCoach);

public sealed record AssignedBlockChanges(string? Title = null, Category? Category = null, int? Weekday = null,
    TimeOnly? StartTime = null, int? DurationMin = null, string? Notes = null, bool? Active = null);

public interface ITeamService
{
    Task<TeamInfo?> GetMyTeamAsync();
    Task<IReadOnlyList<TeamMemberInfo>> GetDirectoryAsync();
    Task<TeamInfo> CreateTeamAsync(string name);
    Task<TeamInfo> JoinTeamAsync(string inviteCode);
    Task<LeaderboardResponse> GetLeaderboardAsync();
    Task<TeamWeekResponse> GetTeamWeekAsync();
    /// <summary>Coach: a member's coach-assigned blocks (coach_team_blocks).</summary>
    Task<IReadOnlyList<ScheduleBlock>> GetMemberAssignedBlocksAsync(Guid userId);
    Task<IReadOnlyList<ScheduleBlock>> UpdateAssignedBlockAsync(Guid blockId, AssignedBlockChanges changes, bool applyToTeam);
}

public sealed record TemplateInfo(Template Template, IReadOnlyList<TemplateBlock> Blocks)
{
    public IReadOnlyDictionary<Category, double> HoursByCategory =>
        Enum.GetValues<Category>().ToDictionary(c => c, c => Blocks.Where(b => b.Category == c).Sum(b => b.DurationMin) / 60.0);
}

public interface ITemplateService
{
    Task<IReadOnlyList<TemplateInfo>> GetTemplatesAsync();
    Task<IReadOnlyList<ScheduleBlock>> ApplyAsync(Guid templateId, bool replaceExisting);
    Task<AssignTemplateResponse> AssignAsync(Guid templateId, Guid? userId, bool replaceExisting);
}

/// <summary>AI schedules: questionnaire, proposals and the weekly review (all need the network).</summary>
public interface IAiScheduleService
{
    /// <summary>Saves the questionnaire and generates an initial proposal (can take about a minute).</summary>
    Task<GenerateScheduleResponse> GenerateAsync(OnboardingAnswers answers);
    /// <summary>Suggests changes after the reviewed week (default: the last completed week).</summary>
    Task<ProposeAdaptationResponse> ProposeAdaptationAsync(DateOnly? weekStart);
    /// <summary>Accepts or rejects a pending proposal; on accept the block cache is replaced with the returned blocks.</summary>
    Task<RespondProposalResponse> RespondAsync(Guid proposalId, bool accept, IReadOnlyList<int>? acceptedChangeIndexes);
    Task<WeeklyReview> GetWeeklyReviewAsync(DateOnly? weekStart);
    /// <summary>The last submitted questionnaire (server row, else this device's copy).</summary>
    Task<OnboardingAnswers?> GetSavedAnswersAsync();
    Task<ProposalInfo?> GetProposalAsync(Guid proposalId);
}

/// <summary>Owner-only tracking tables written through PostgREST: quest_feedback, sleep_logs, weekly_checkins.</summary>
public interface ITrackingService
{
    Task<QuestFeedback?> GetFeedbackAsync(Guid questId);
    Task<QuestFeedback> SaveFeedbackAsync(QuestFeedback feedback);
    Task<SleepLog?> GetSleepLogAsync(DateOnly localDate);
    Task<SleepLog> SaveSleepLogAsync(SleepLog log);
    Task<WeeklyCheckin?> GetCheckinAsync(DateOnly weekStart);
    Task<WeeklyCheckin> SaveCheckinAsync(WeeklyCheckin checkin);
}

public interface IAnalytics
{
    void Identify(Guid userId, UserRole role);
    void Capture(string eventName, IReadOnlyDictionary<string, object?>? properties = null);
}
