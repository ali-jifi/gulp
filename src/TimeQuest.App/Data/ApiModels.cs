using System.Text.Json;
using System.Text.Json.Serialization;
using TimeQuest.Core.Models;

namespace TimeQuest.App.Data;

// Edge Function request/response shapes (supabase/README.md). Serialized with snake_case naming.

public static class ApiJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };
}

public sealed record Stats(
    int TotalXp, int Level, int LevelXpStart, int NextLevelXp,
    int WeeklyXp, int DayXp, int StreakDays, int StreakBonusPct, IReadOnlyList<string> Cosmetics)
{
    public static Stats Empty { get; } = new(0, 1, 0, 100, 0, 0, 0, 0, []);
}

public sealed record XpAward(string Kind, int Amount);

/// <summary>quest_instances row as returned by Edge Functions.</summary>
public sealed record QuestJson(
    Guid Id, Guid? BlockId, Guid UserId, string Title, string Category, string LocalDate,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Status, DateTimeOffset? CompletedAt, string? SkipReason)
{
    public QuestInstance ToModel() => new QuestRow
    {
        Id = Id, BlockId = BlockId, UserId = UserId, Title = Title, Category = Category, LocalDate = LocalDate,
        StartsAt = StartsAt, EndsAt = EndsAt, Status = Status, CompletedAt = CompletedAt, SkipReason = SkipReason,
    }.ToModel();
}

public sealed record BlockJson(
    Guid Id, Guid UserId, string Title, string Category, int Weekday, string StartTime, int DurationMin, string? Notes,
    Guid? AssignedBy, Guid? SourceTemplateId, Guid? SourceTemplateBlockId, bool Active, Guid? SourceProposalId = null)
{
    public ScheduleBlock ToModel() => new BlockRow
    {
        Id = Id, UserId = UserId, Title = Title, Category = Category, Weekday = Weekday, StartTime = StartTime, DurationMin = DurationMin,
        Notes = Notes, AssignedBy = AssignedBy, SourceTemplateId = SourceTemplateId, SourceTemplateBlockId = SourceTemplateBlockId, Active = Active,
        SourceProposalId = SourceProposalId,
    }.ToModel();
}

public sealed record CompleteQuestResponse(QuestJson Quest, IReadOnlyList<XpAward> XpAwarded, int XpTotalAwarded, Stats Stats);
public sealed record SkipQuestResponse(QuestJson Quest);
public sealed record AckBreakResponse(Guid QuestId, IReadOnlyList<XpAward> XpAwarded, int XpTotalAwarded, Stats Stats);
public sealed record MyStatsResponse(Stats Stats, PlayerCard? Card = null);
public sealed record ApplyTemplateResponse(Guid TemplateId, IReadOnlyList<BlockJson> Blocks);
public sealed record AssignedCount(Guid UserId, int BlocksCreated);
public sealed record AssignTemplateResponse(Guid TemplateId, Guid TeamId, IReadOnlyList<AssignedCount> Assigned, int BlocksCreated);
public sealed record UpdateAssignedBlockResponse(IReadOnlyList<BlockJson> Blocks);

public sealed record TeamJson(Guid Id, string Name, Guid? CoachId = null, string? InviteCode = null);
public sealed record CreateTeamResponse(TeamJson Team);
public sealed record JoinTeamResponse(TeamJson Team, DateTimeOffset JoinedAt);

public sealed record LeaderboardEntry(int Rank, Guid UserId, string DisplayName, int AvatarBase, int Level, int WeeklyXp, int StreakDays, PlayerCard? Card = null)
{
    /// <summary>The server card, or a plain one for servers that predate cards.</summary>
    public PlayerCard PlayerCard => Card ?? new PlayerCard(UserId, DisplayName, AvatarBase, Level);
}
public sealed record LeaderboardResponse(TeamJson Team, IReadOnlyList<LeaderboardEntry> Entries);

public sealed record TeamDay(string Date, int Weekday, int Total, int Completed, int Skipped, int Missed, int Scheduled, int? CompletionPct);
public sealed record TeamAthlete(
    Guid UserId, string DisplayName, int AvatarBase, int Level, int WeeklyXp, int StreakDays,
    int WeekTotal, int WeekCompleted, int? WeekCompletionPct, IReadOnlyList<TeamDay> Days, PlayerCard? Card = null);
public sealed record TeamWeekResponse(TeamJson Team, string WeekStart, IReadOnlyList<string> Dates, IReadOnlyList<TeamAthlete> Athletes, IReadOnlyList<LeaderboardEntry> Leaderboard);

public sealed record ApiErrorBody(ApiError Error);
public sealed record ApiError(string Code, string Message, JsonElement? Details);

/// <summary>Non-2xx Edge Function response, with the contract's error code (e.g. "outside_window").</summary>
public sealed class ApiException(int status, string code, string message, JsonElement? details = null) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public JsonElement? Details { get; } = details;

    public DateTimeOffset? DetailTime(string name) =>
        Details is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty(name, out var v) && v.TryGetDateTimeOffset(out var t) ? t : null;
}

/// <summary>Thrown when a write is attempted while offline or not configured.</summary>
public sealed class OfflineException() : Exception("You're offline. Changes are disabled until the connection is back.");
