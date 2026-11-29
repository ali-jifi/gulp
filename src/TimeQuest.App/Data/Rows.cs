using System.Globalization;
using System.Text.Json.Serialization;
using Supabase.Postgrest.Attributes;
using Supabase.Postgrest.Models;
using TimeQuest.Core.Models;

namespace TimeQuest.App.Data;

// PostgREST row models (column names per supabase/README.md). Mapped to TimeQuest.Core records via ToModel().

[Table("profiles")]
public sealed class ProfileRow : BaseModel
{
    [PrimaryKey("id", true)] public Guid Id { get; set; }
    [Column("display_name")] public string DisplayName { get; set; } = "";
    // Never written by the client: role changes go through team-action set_account_role.
    [Column("role", ignoreOnInsert: true, ignoreOnUpdate: true)] public string Role { get; set; } = "athlete";
    [Column("timezone")] public string Timezone { get; set; } = "UTC";
    [Column("avatar_base")] public int AvatarBase { get; set; } = 1;
    [Column("break_every_min")] public int BreakEveryMin { get; set; } = Defaults.BreakEveryMin;
    [Column("break_len_min")] public int BreakLenMin { get; set; } = Defaults.BreakLenMin;
    [Column("daily_screen_cap_min")] public int DailyScreenCapMin { get; set; } = Defaults.DailyScreenCapMin;
    [Column("reminder_lead_min")] public int ReminderLeadMin { get; set; } = Defaults.ReminderLeadMin;

    public Profile ToModel() => new(Id, DisplayName, DbEnum.Parse<UserRole>(Role), Timezone, AvatarBase,
        BreakEveryMin, BreakLenMin, DailyScreenCapMin, ReminderLeadMin);

    public static ProfileRow From(Profile p) => new()
    {
        Id = p.Id, DisplayName = p.DisplayName, Role = DbEnum.ToDb(p.Role), Timezone = p.TimeZone, AvatarBase = p.AvatarBase,
        BreakEveryMin = p.BreakEveryMin, BreakLenMin = p.BreakLenMin, DailyScreenCapMin = p.DailyScreenCapMin, ReminderLeadMin = p.ReminderLeadMin,
    };
}

public abstract class BlockRowBase : BaseModel
{
    [PrimaryKey("id", false)] public Guid Id { get; set; }
    [Column("user_id")] public Guid UserId { get; set; }
    [Column("title")] public string Title { get; set; } = "";
    [Column("category")] public string Category { get; set; } = "Game";
    [Column("weekday")] public int Weekday { get; set; }
    [Column("start_time")] public string StartTime { get; set; } = "00:00:00";
    [Column("duration_min")] public int DurationMin { get; set; }
    [Column("notes", JsonIgnoreCondition.Never)] public string? Notes { get; set; }
    [Column("assigned_by", JsonIgnoreCondition.Never, ignoreOnUpdate: true)] public Guid? AssignedBy { get; set; }
    [Column("source_template_id", JsonIgnoreCondition.WhenWritingNull, ignoreOnUpdate: true)] public Guid? SourceTemplateId { get; set; }
    [Column("source_template_block_id", JsonIgnoreCondition.WhenWritingNull, ignoreOnUpdate: true)] public Guid? SourceTemplateBlockId { get; set; }
    [Column("active")] public bool Active { get; set; } = true;
    /// <summary>Set only by respond-proposal; never written by the client (absent from coach_team_blocks).</summary>
    [Column("source_proposal_id", JsonIgnoreCondition.WhenWritingNull, ignoreOnInsert: true, ignoreOnUpdate: true)] public Guid? SourceProposalId { get; set; }

    public ScheduleBlock ToModel() => new(Id, UserId, Title, DbEnum.Parse<Category>(Category), Weekday,
        TimeOnly.Parse(StartTime, CultureInfo.InvariantCulture), DurationMin, Notes, AssignedBy, SourceTemplateId, Active, SourceTemplateBlockId,
        SourceProposalId);

    protected void CopyFrom(ScheduleBlock b)
    {
        Id = b.Id; UserId = b.UserId; Title = b.Title; Category = DbEnum.ToDb(b.Category); Weekday = b.Weekday;
        StartTime = b.StartTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture); DurationMin = b.DurationMin; Notes = b.Notes;
        AssignedBy = b.AssignedBy; SourceTemplateId = b.SourceTemplateId; SourceTemplateBlockId = b.SourceTemplateBlockId; Active = b.Active;
        SourceProposalId = b.SourceProposalId;
    }
}

[Table("schedule_blocks")]
public sealed class BlockRow : BlockRowBase
{
    public static BlockRow From(ScheduleBlock b)
    {
        var row = new BlockRow();
        row.CopyFrom(b);
        return row;
    }
}

/// <summary>Coach view of team members' blocks (notes hidden on athletes' own blocks).</summary>
[Table("coach_team_blocks")]
public sealed class CoachBlockRow : BlockRowBase;

[Table("quest_instances")]
public sealed class QuestRow : BaseModel
{
    [PrimaryKey("id", false)] public Guid Id { get; set; }
    [Column("block_id")] public Guid? BlockId { get; set; }
    [Column("user_id")] public Guid UserId { get; set; }
    [Column("title")] public string Title { get; set; } = "";
    [Column("category")] public string Category { get; set; } = "Game";
    [Column("local_date")] public string LocalDate { get; set; } = "";
    [Column("starts_at")] public DateTimeOffset StartsAt { get; set; }
    [Column("ends_at")] public DateTimeOffset EndsAt { get; set; }
    [Column("status")] public string Status { get; set; } = "scheduled";
    [Column("completed_at")] public DateTimeOffset? CompletedAt { get; set; }
    [Column("skip_reason")] public string? SkipReason { get; set; }

    public QuestInstance ToModel() => new(Id, BlockId, UserId, StartsAt.ToUniversalTime(), EndsAt.ToUniversalTime(),
        DbEnum.Parse<QuestStatus>(Status), CompletedAt,
        SkipReason is null ? null : DbEnum.Parse<SkipReason>(SkipReason),
        Title, DbEnum.Parse<Category>(Category),
        DateOnly.TryParse(LocalDate, CultureInfo.InvariantCulture, out var d) ? d : null);
}

[Table("xp_events")]
public sealed class XpEventRow : BaseModel
{
    [PrimaryKey("id", false)] public Guid Id { get; set; }
    [Column("user_id")] public Guid UserId { get; set; }
    [Column("quest_id")] public Guid? QuestId { get; set; }
    [Column("amount")] public int Amount { get; set; }
    [Column("kind")] public string Kind { get; set; } = "quest";
    [Column("local_date")] public string LocalDate { get; set; } = "";
    [Column("created_at")] public DateTimeOffset CreatedAt { get; set; }

    public XpEvent ToModel() => new(Id, UserId, QuestId, Amount, DbEnum.Parse<XpKind>(Kind), CreatedAt,
        DateOnly.TryParse(LocalDate, CultureInfo.InvariantCulture, out var d) ? d : null);
}

[Table("templates")]
public sealed class TemplateRow : BaseModel
{
    [PrimaryKey("id", false)] public Guid Id { get; set; }
    [Column("name")] public string Name { get; set; } = "";
    [Column("description")] public string Description { get; set; } = "";
    [Column("target_hours_week")] public decimal TargetHoursWeek { get; set; }
    [Column("created_by")] public Guid? CreatedBy { get; set; }
    [Column("is_seed")] public bool IsSeed { get; set; }

    public Template ToModel() => new(Id, Name, Description, TargetHoursWeek, CreatedBy, IsSeed);
}

[Table("template_blocks")]
public sealed class TemplateBlockRow : BaseModel
{
    [PrimaryKey("id", false)] public Guid Id { get; set; }
    [Column("template_id")] public Guid TemplateId { get; set; }
    [Column("title")] public string Title { get; set; } = "";
    [Column("category")] public string Category { get; set; } = "Game";
    [Column("weekday")] public int Weekday { get; set; }
    [Column("start_time")] public string StartTime { get; set; } = "00:00:00";
    [Column("duration_min")] public int DurationMin { get; set; }

    public TemplateBlock ToModel() => new(Id, TemplateId, Title, DbEnum.Parse<Category>(Category), Weekday,
        TimeOnly.Parse(StartTime, CultureInfo.InvariantCulture), DurationMin);
}

[Table("teams")]
public sealed class TeamRow : BaseModel
{
    [PrimaryKey("id", false)] public Guid Id { get; set; }
    [Column("name")] public string Name { get; set; } = "";
    [Column("coach_id")] public Guid CoachId { get; set; }
    [Column("invite_code")] public string InviteCode { get; set; } = "";
}

[Table("team_directory")]
public sealed class TeamDirectoryRow : BaseModel
{
    [Column("team_id")] public Guid TeamId { get; set; }
    [Column("user_id")] public Guid UserId { get; set; }
    [Column("display_name")] public string DisplayName { get; set; } = "";
    [Column("avatar_base")] public int AvatarBase { get; set; } = 1;
    [Column("role")] public string Role { get; set; } = "athlete";
    [Column("is_coach")] public bool IsCoach { get; set; }
}

/// <summary>announcements row as delivered by Realtime (inserts for the user's team).</summary>
[Table("announcements")]
public sealed class AnnouncementRow : BaseModel
{
    [PrimaryKey("id", false)] public Guid Id { get; set; }
    [Column("team_id")] public Guid TeamId { get; set; }
    [Column("author_id")] public Guid AuthorId { get; set; }
    [Column("body")] public string Body { get; set; } = "";
    [Column("created_at")] public DateTimeOffset CreatedAt { get; set; }
}
