using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

public enum TeamPermission
{
    ViewCompletionGrid, AssignTemplates, SetGoal, PostAnnouncement, DeleteAnyAnnouncement, SetTeamChallenge,
    RemoveMember, RegenerateInviteCode, SetTeamRoles, Leave,
}

/// <summary>What each team role may do (the server enforces the same rules).</summary>
public static class TeamPermissions
{
    public static bool Can(TeamRole role, TeamPermission permission) => permission switch
    {
        TeamPermission.ViewCompletionGrid or TeamPermission.AssignTemplates or TeamPermission.SetGoal or TeamPermission.DeleteAnyAnnouncement
            => role is TeamRole.Owner or TeamRole.Assistant,
        TeamPermission.PostAnnouncement or TeamPermission.SetTeamChallenge
            => role is TeamRole.Owner or TeamRole.Assistant or TeamRole.Captain,
        TeamPermission.RemoveMember or TeamPermission.RegenerateInviteCode or TeamPermission.SetTeamRoles
            => role is TeamRole.Owner,
        TeamPermission.Leave => role is not TeamRole.Owner,
        _ => false,
    };

    /// <summary>The author, the owner or an assistant can delete an announcement.</summary>
    public static bool CanDeleteAnnouncement(TeamRole role, bool isAuthor) => isAuthor || Can(role, TeamPermission.DeleteAnyAnnouncement);
}

/// <summary>Input limits for team actions; each method returns an error message or null.</summary>
public static class SocialValidation
{
    public const int AnnouncementMaxLength = 280;
    public const int TitleMaxLength = 24;
    public const int MaxOpenChallengesPerWeek = 3;

    public static (int Min, int Max) GoalTargetRange(GoalKind kind) => kind switch
    {
        GoalKind.TeamXp => (100, 100_000),
        GoalKind.AvgCompletion => (10, 100),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static string? Announcement(string? body)
    {
        var length = body?.Trim().Length ?? 0;
        if (length == 0) return "Write something first.";
        return length > AnnouncementMaxLength ? $"Announcements are at most {AnnouncementMaxLength} characters." : null;
    }

    public static string? GoalTarget(GoalKind kind, int target)
    {
        var (min, max) = GoalTargetRange(kind);
        if (target >= min && target <= max) return null;
        return kind == GoalKind.TeamXp ? $"Team XP goals are {min}-{max} XP." : $"Completion goals are {min}-{max}%.";
    }

    public static string? Title(string? text)
    {
        var length = text?.Trim().Length ?? 0;
        return length is >= 1 and <= TitleMaxLength ? null : $"Titles are 1-{TitleMaxLength} characters.";
    }

    /// <summary>The weekly team challenge can be changed until Wednesday 00:00 of the week (owner's time zone).</summary>
    public static bool CanChangeTeamChallenge(DateOnly ownerToday, DateOnly weekStart) => ownerToday >= weekStart && ownerToday < weekStart.AddDays(2);
}
