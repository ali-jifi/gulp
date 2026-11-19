using System.Text.Json;
using System.Text.Json.Serialization;
using Supabase.Postgrest.Attributes;
using Supabase.Postgrest.Models;
using TimeQuest.Core.Models;

namespace TimeQuest.App.Data;

// AI scheduling + tracking shapes (supabase/README.md "AI schedules"). Edge Function JSON uses ApiJson (snake_case).

public sealed record GenerateScheduleResponse(
    Guid ProposalId, string Kind, string Summary, IReadOnlyList<ProposedBlock> Blocks, IReadOnlyList<Guideline> Guidelines,
    string? Model, DateTimeOffset CreatedAt);

public sealed record ProposeAdaptationResponse(
    Guid ProposalId, string Kind, string? WeekStart, string Summary, IReadOnlyList<ProposalChange> Changes,
    IReadOnlyList<ProposedBlock> Blocks, WeeklyReview? Review, IReadOnlyList<Guideline> Guidelines, string? Model,
    DateTimeOffset CreatedAt, bool Existing);

public sealed record ProposalDecision(Guid Id, string Status, IReadOnlyList<int>? AcceptedChangeIndexes);
public sealed record RespondProposalResponse(ProposalDecision Proposal, IReadOnlyList<BlockJson> Blocks);

public sealed record WeeklyReviewResponse(WeeklyReview Review);

public sealed record WeeklyReview(
    string WeekStart, string WeekEnd, ReviewCompletion Completion, IReadOnlyList<ReviewCategory> ByCategory, int ScreenMinCompleted,
    ReviewBreakAck BreakAck, ReviewFeedback Feedback, ReviewSleep Sleep, ReviewCheckin? Checkin,
    IReadOnlyList<ReviewSkippedBlock> MostSkippedBlocks, IReadOnlyDictionary<string, int> SkipsByTimeOfDay,
    IReadOnlyDictionary<string, int> SkipReasons, int StreakDays, ReviewDeltas Deltas, IReadOnlyList<ReviewFlag> Flags);

public sealed record ReviewCompletion(int Total, int Completed, int Skipped, int Missed, int Scheduled, int? Rate);
public sealed record ReviewCategory(string Category, int Total, int Completed, int? Rate, int PlannedMin, int CompletedMin);
public sealed record ReviewBreakAck(int Expected, int Acknowledged, int? Rate);
public sealed record ReviewFeedback(int Count, double? AvgEnergy, double? AvgPerformance, IReadOnlyDictionary<string, int> Effort);
public sealed record ReviewSleep(int Nights, double? AvgDurationMin, double? AvgQuality);
public sealed record ReviewCheckin(int Fatigue, int Soreness, IReadOnlyList<string> SorenessAreas, int Satisfaction);
public sealed record ReviewSkippedBlock(Guid? BlockId, string Title, string Category, int Skipped, int Missed);
public sealed record ReviewDeltas(
    double? CompletionRate, double? ScreenMinCompleted, double? AvgEnergy, double? AvgSleepMin, double? Fatigue, double? Soreness, double? Satisfaction);
public sealed record ReviewFlag(string Code, string Detail, Guid? BlockId = null, string? Title = null);

/// <summary>A stored proposal as the quest detail needs it (cached per id).</summary>
public sealed record ProposalInfo(
    Guid Id, string Kind, string Status, IReadOnlyList<ProposedBlock> ProposedBlocks, IReadOnlyList<ProposalChange>? Changes,
    IReadOnlyList<int>? AcceptedChangeIndexes);

public sealed record QuestFeedback(Guid QuestId, EffortRating Effort, int Energy, int? Performance, string? Note);
public sealed record SleepLog(DateOnly LocalDate, DateTimeOffset BedAt, DateTimeOffset WakeAt, int? Quality);
public sealed record WeeklyCheckin(DateOnly WeekStart, int Fatigue, int Soreness, IReadOnlyList<string> SorenessAreas, int Satisfaction);

// PostgREST rows (jsonb columns are read as JsonElement and mapped with ApiJson).

[Table("schedule_proposals")]
public sealed class ProposalRow : BaseModel
{
    [PrimaryKey("id", false)] public Guid Id { get; set; }
    [Column("kind")] public string Kind { get; set; } = "initial";
    [Column("status")] public string Status { get; set; } = "pending";
    [Column("proposed_blocks")] public JsonElement? ProposedBlocks { get; set; }
    [Column("changes")] public JsonElement? Changes { get; set; }
    [Column("accepted_change_indexes")] public List<int>? AcceptedChangeIndexes { get; set; }

    public ProposalInfo ToInfo() => new(Id, Kind, Status, FromJson<List<ProposedBlock>>(ProposedBlocks) ?? [],
        FromJson<List<ProposalChange>>(Changes), AcceptedChangeIndexes);

    internal static T? FromJson<T>(JsonElement? token) where T : class =>
        token is not { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } t ? null : t.Deserialize<T>(ApiJson.Options);
}

[Table("onboarding_answers")]
public sealed class OnboardingAnswersRow : BaseModel
{
    [PrimaryKey("user_id", false)] public Guid UserId { get; set; }
    [Column("answers")] public JsonElement? Answers { get; set; }

    public OnboardingAnswers? ToModel() => ProposalRow.FromJson<OnboardingAnswers>(Answers);
}

[Table("quest_feedback")]
public sealed class QuestFeedbackRow : BaseModel
{
    [PrimaryKey("quest_id", true)] public Guid QuestId { get; set; }
    [Column("user_id")] public Guid UserId { get; set; }
    [Column("effort")] public string Effort { get; set; } = "just_right";
    [Column("energy")] public int Energy { get; set; } = 3;
    [Column("performance", JsonIgnoreCondition.Never)] public int? Performance { get; set; }
    [Column("note", JsonIgnoreCondition.Never)] public string? Note { get; set; }

    public QuestFeedback ToModel() => new(QuestId, DbEnum.Parse<EffortRating>(Effort), Energy, Performance, Note);
}

[Table("sleep_logs")]
public sealed class SleepLogRow : BaseModel
{
    [PrimaryKey("user_id", true)] public Guid UserId { get; set; }
    [PrimaryKey("local_date", true)] public string LocalDate { get; set; } = "";
    [Column("bed_at")] public DateTimeOffset BedAt { get; set; }
    [Column("wake_at")] public DateTimeOffset WakeAt { get; set; }
    [Column("quality", JsonIgnoreCondition.Never)] public int? Quality { get; set; }

    public SleepLog ToModel() => new(DateOnly.Parse(LocalDate, System.Globalization.CultureInfo.InvariantCulture), BedAt, WakeAt, Quality);
}

[Table("weekly_checkins")]
public sealed class WeeklyCheckinRow : BaseModel
{
    [PrimaryKey("user_id", true)] public Guid UserId { get; set; }
    [PrimaryKey("week_start", true)] public string WeekStart { get; set; } = "";
    [Column("fatigue")] public int Fatigue { get; set; }
    [Column("soreness")] public int Soreness { get; set; }
    [Column("soreness_areas")] public List<string> SorenessAreas { get; set; } = [];
    [Column("satisfaction")] public int Satisfaction { get; set; }

    public WeeklyCheckin ToModel() => new(DateOnly.Parse(WeekStart, System.Globalization.CultureInfo.InvariantCulture), Fatigue, Soreness, SorenessAreas, Satisfaction);
}
