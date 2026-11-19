namespace TimeQuest.Core.Models;

public static class Defaults
{
    public const int BreakEveryMin = 60;
    public const int BreakEveryMinFloor = 30;
    public const int BreakEveryMinCeiling = 120;
    public const int BreakLenMin = 10;
    public const int ReminderLeadMin = 10;
    public const int ReminderLeadMinCeiling = 60;
    public const int DailyScreenCapMin = 480;
    public const int MinBlockDurationMin = 15;
    public const int MaxBlockDurationMin = 240;
    public const int QuestHorizonDays = 14;
}

/// <summary>profiles. TimeZone is an IANA id (e.g. "America/Chicago").</summary>
public sealed record Profile(
    Guid Id,
    string DisplayName,
    UserRole Role,
    string TimeZone,
    int AvatarBase,
    int BreakEveryMin = Defaults.BreakEveryMin,
    int BreakLenMin = Defaults.BreakLenMin,
    int DailyScreenCapMin = Defaults.DailyScreenCapMin,
    int ReminderLeadMin = Defaults.ReminderLeadMin);

/// <summary>teams</summary>
public sealed record Team(Guid Id, string Name, Guid CoachId, string InviteCode);

/// <summary>team_members</summary>
public sealed record TeamMember(Guid TeamId, Guid UserId, DateTimeOffset JoinedAt);

/// <summary>templates</summary>
public sealed record Template(Guid Id, string Name, string Description, decimal TargetHoursWeek, Guid? CreatedBy, bool IsSeed);

/// <summary>Shared shape of template_blocks and schedule_blocks.</summary>
public interface IBlock
{
    Guid Id { get; }
    string Title { get; }
    Category Category { get; }
    /// <summary>ISO weekday 1..7 (1 = Monday).</summary>
    int Weekday { get; }
    /// <summary>Local start time in the profile's time zone.</summary>
    TimeOnly StartTime { get; }
    int DurationMin { get; }
}

public static class BlockExtensions
{
    public static DayOfWeek DayOfWeek(this IBlock b) => IsoWeekday.ToDayOfWeek(b.Weekday);

    public static int StartMinute(this IBlock b) => b.StartTime.Hour * 60 + b.StartTime.Minute;

    /// <summary>Minutes since local midnight at which the block ends; 1440 means 24:00.</summary>
    public static int EndMinute(this IBlock b) => b.StartMinute() + b.DurationMin;
}

/// <summary>template_blocks</summary>
public sealed record TemplateBlock(
    Guid Id,
    Guid TemplateId,
    string Title,
    Category Category,
    int Weekday,
    TimeOnly StartTime,
    int DurationMin) : IBlock;

/// <summary>schedule_blocks. AssignedBy not null means coach-locked; SourceProposalId = the AI proposal that created/last changed it.</summary>
public sealed record ScheduleBlock(
    Guid Id,
    Guid UserId,
    string Title,
    Category Category,
    int Weekday,
    TimeOnly StartTime,
    int DurationMin,
    string? Notes = null,
    Guid? AssignedBy = null,
    Guid? SourceTemplateId = null,
    bool Active = true,
    Guid? SourceTemplateBlockId = null,
    Guid? SourceProposalId = null) : IBlock
{
    public bool IsAssigned => AssignedBy is not null;
}

/// <summary>
/// quest_instances. StartsAt/EndsAt are UTC. BlockId is null once the block is deleted; Title/Category are
/// snapshotted by the server and LocalDate is the owner's local day (null when built client-side).
/// </summary>
public sealed record QuestInstance(
    Guid Id,
    Guid? BlockId,
    Guid UserId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    QuestStatus Status = QuestStatus.Scheduled,
    DateTimeOffset? CompletedAt = null,
    SkipReason? SkipReason = null,
    string? Title = null,
    Category? Category = null,
    DateOnly? LocalDate = null)
{
    public int DurationMin => (int)(EndsAt - StartsAt).TotalMinutes;
}

/// <summary>xp_events (append-only ledger). LocalDate is the quest's local day in the owner's time zone.</summary>
public sealed record XpEvent(Guid Id, Guid UserId, Guid? QuestId, int Amount, XpKind Kind, DateTimeOffset CreatedAt, DateOnly? LocalDate = null);

/// <summary>
/// A dated quest joined with its block's title and category. Produced by <see cref="Rules.QuestGenerator"/>
/// (QuestId null) or built from stored rows with <see cref="From"/>. Input to break and reminder planning.
/// </summary>
public sealed record ScheduledQuest(
    Guid BlockId,
    string Title,
    Category Category,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    Guid? QuestId = null,
    QuestStatus Status = QuestStatus.Scheduled)
{
    public int DurationMin => (int)(EndsAt - StartsAt).TotalMinutes;

    public static ScheduledQuest From(QuestInstance quest, IBlock block) =>
        new(quest.BlockId ?? block.Id, block.Title, block.Category, quest.StartsAt, quest.EndsAt, quest.Id, quest.Status);

    /// <summary>
    /// From a stored row using its snapshotted title/category. A quest whose block was deleted uses its own Id
    /// as BlockId so reminder ids stay unique.
    /// </summary>
    public static ScheduledQuest From(QuestInstance quest) =>
        new(quest.BlockId ?? quest.Id,
            quest.Title ?? throw new ArgumentException("Quest has no title snapshot.", nameof(quest)),
            quest.Category ?? throw new ArgumentException("Quest has no category snapshot.", nameof(quest)),
            quest.StartsAt, quest.EndsAt, quest.Id, quest.Status);
}
