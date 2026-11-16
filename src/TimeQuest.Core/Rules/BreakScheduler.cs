using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

public enum BreakPromptKind { Stretch, Hydrate, EyeRest, Walk }

public sealed record BreakPrompt(BreakPromptKind Kind, string Title, string Text);

/// <summary>A health break inside a Game/Mechanics session. Id is stable for the same start instant.</summary>
public sealed record BreakSlot(string Id, DateTimeOffset StartsAt, DateTimeOffset EndsAt, BreakPrompt Prompt, Guid BlockId);

public static class BreakScheduler
{
    public static IReadOnlyList<BreakPrompt> Prompts { get; } =
    [
        new(BreakPromptKind.Stretch, "Stretch break", "Stand up and stretch your wrists, neck and shoulders."),
        new(BreakPromptKind.Hydrate, "Hydrate", "Grab a glass of water before the next game."),
        new(BreakPromptKind.EyeRest, "Rest your eyes", "Look at something 20 feet away for 20 seconds, then close your eyes for a minute."),
        new(BreakPromptKind.Walk, "Take a walk", "Get up and walk around for a few minutes."),
    ];

    public static BreakPrompt PromptFor(int index) => Prompts[((index % Prompts.Count) + Prompts.Count) % Prompts.Count];

    public static int ClampBreakEvery(int minutes) => Math.Clamp(minutes, Defaults.BreakEveryMinFloor, Defaults.BreakEveryMinCeiling);

    public static int ClampBreakLength(int minutes) => Math.Clamp(minutes, 1, 30);

    /// <summary>
    /// Breaks for Game/Mechanics quests. Touching or overlapping play quests form one continuous session.
    /// Within a session, break k starts after k * every minutes of play (break time itself is not play)
    /// and only if it starts before the session ends. Skipped and missed quests are ignored.
    /// Prompts rotate in order across the returned breaks.
    /// </summary>
    public static IReadOnlyList<BreakSlot> Schedule(IEnumerable<ScheduledQuest> quests, int breakEveryMin = Defaults.BreakEveryMin, int breakLenMin = Defaults.BreakLenMin)
    {
        var every = TimeSpan.FromMinutes(ClampBreakEvery(breakEveryMin));
        var len = TimeSpan.FromMinutes(ClampBreakLength(breakLenMin));
        var play = quests
            .Where(q => q.Category.IsPlay() && q.Status is QuestStatus.Scheduled or QuestStatus.Completed && q.EndsAt > q.StartsAt)
            .OrderBy(q => q.StartsAt)
            .ToList();

        var result = new List<BreakSlot>();
        var i = 0;
        while (i < play.Count)
        {
            var session = new List<ScheduledQuest> { play[i] };
            var sessionEnd = play[i].EndsAt;
            for (i++; i < play.Count && play[i].StartsAt <= sessionEnd; i++)
            {
                session.Add(play[i]);
                if (play[i].EndsAt > sessionEnd) sessionEnd = play[i].EndsAt;
            }

            var sessionStart = session[0].StartsAt;
            for (var k = 1; ; k++)
            {
                var start = sessionStart + every * k + len * (k - 1);
                if (start >= sessionEnd) break;
                var owner = session.Last(q => q.StartsAt <= start);
                result.Add(new BreakSlot($"break:{start.ToUnixTimeSeconds()}", start, start + len, PromptFor(result.Count), owner.BlockId));
            }
        }
        return result;
    }
}
