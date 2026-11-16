using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

public enum CompletionDenialReason { None, TooEarly, TooLate, NotScheduled }

public sealed record CompletionCheck(bool CanComplete, CompletionDenialReason Reason, DateTimeOffset OpensAt, DateTimeOffset ClosesAt);

/// <summary>A quest can be completed from 50% of its duration until 6 hours after its end (both inclusive).</summary>
public static class CompletionWindow
{
    public static readonly TimeSpan GraceAfterEnd = TimeSpan.FromHours(6);

    public static DateTimeOffset OpensAt(DateTimeOffset startsAt, DateTimeOffset endsAt) => startsAt + (endsAt - startsAt) / 2;

    public static DateTimeOffset ClosesAt(DateTimeOffset endsAt) => endsAt + GraceAfterEnd;

    public static CompletionCheck Check(DateTimeOffset startsAt, DateTimeOffset endsAt, DateTimeOffset now)
    {
        var opens = OpensAt(startsAt, endsAt);
        var closes = ClosesAt(endsAt);
        var reason = now < opens ? CompletionDenialReason.TooEarly
            : now > closes ? CompletionDenialReason.TooLate
            : CompletionDenialReason.None;
        return new CompletionCheck(reason == CompletionDenialReason.None, reason, opens, closes);
    }

    public static CompletionCheck Check(QuestInstance quest, DateTimeOffset now)
    {
        var check = Check(quest.StartsAt, quest.EndsAt, now);
        return quest.Status == QuestStatus.Scheduled ? check : check with { CanComplete = false, Reason = CompletionDenialReason.NotScheduled };
    }
}
