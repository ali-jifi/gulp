using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

public sealed record BlockRationale(string Text, IReadOnlyList<string> GuidelineIds);

/// <summary>
/// Finds why an AI proposal created a schedule block (schedule_blocks.source_proposal_id -> the proposal), matching by
/// title, weekday and start time. Adaptive proposals explain blocks through their accepted add/modify changes.
/// </summary>
public static class ProposalMatcher
{
    public static BlockRationale? Find(IBlock block, IReadOnlyList<ProposedBlock> proposed,
        IReadOnlyList<ProposalChange>? changes = null, IReadOnlyList<int>? acceptedChangeIndexes = null)
    {
        if (changes is not null)
        {
            for (var i = changes.Count - 1; i >= 0; i--)
            {
                var c = changes[i];
                if (acceptedChangeIndexes is not null && !acceptedChangeIndexes.Contains(i)) continue;
                if (c.Action is "add" or "modify" && c.After is { } a && Matches(block, a.Title, a.Weekday, a.StartTime))
                    return new BlockRationale(c.Reason, c.GuidelineIds ?? []);
            }
        }
        var p = proposed.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Rationale) && Matches(block, p.Title, p.Weekday, p.StartTime));
        return p is null ? null : new BlockRationale(p.Rationale!, p.GuidelineIds ?? []);
    }

    public static bool Matches(IBlock block, string title, int weekday, string startTime) =>
        block.Weekday == weekday
        && string.Equals(block.Title.Trim(), title.Trim(), StringComparison.OrdinalIgnoreCase)
        && AnswersValidator.ParseHm(startTime) == block.StartMinute();
}
