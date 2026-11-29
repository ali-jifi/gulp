using TimeQuest.Core.Models;

namespace TimeQuest.App.ViewModels;

/// <summary>Display labels and score formats for team, competition and season values.</summary>
public static class SocialText
{
    public static readonly (BoardKind Kind, string Label)[] Boards =
    [
        (BoardKind.Xp, "XP"), (BoardKind.Completion, "Completion"), (BoardKind.Physical, "Physical"), (BoardKind.Mechanics, "Mechanics"),
        (BoardKind.Game, "Game"), (BoardKind.Review, "Review"), (BoardKind.Recovery, "Recovery"),
    ];

    public static readonly (TeamChallengeKind Kind, string Label)[] TeamChallenges =
    [
        (TeamChallengeKind.BreakAcks, "Most break acknowledgements"), (TeamChallengeKind.BalanceDays, "Most balance-bonus days"),
        (TeamChallengeKind.PhysicalMinutes, "Most Physical minutes"), (TeamChallengeKind.Completion, "Highest week completion"),
        (TeamChallengeKind.PerfectDays, "Most perfect days"), (TeamChallengeKind.Streak, "Longest streak"),
    ];

    public static readonly (ChallengeMetric Metric, string Label)[] Metrics =
    [
        (ChallengeMetric.Xp, "Weekly XP"), (ChallengeMetric.PhysicalMinutes, "Physical minutes"), (ChallengeMetric.Completion, "Week completion %"),
    ];

    public static string BoardScore(string board, int score) => board switch
    {
        "xp" => $"{score:N0} XP",
        "completion" => $"{score}%",
        _ => $"{score:N0} min",
    };

    public static string TeamChallengeScore(string kind, int score) => kind switch
    {
        "break_acks" => score == 1 ? "1 break" : $"{score} breaks",
        "physical_minutes" => $"{score:N0} min",
        "completion" => $"{score}%",
        _ => score == 1 ? "1 day" : $"{score} days",
    };

    public static string MetricLabel(string metric) =>
        DbEnum.TryParse<ChallengeMetric>(metric, out var m) ? Metrics.First(x => x.Metric == m).Label : metric;

    public static string MetricScore(string metric, int? score) => score is not { } s ? "-" : metric switch
    {
        "xp" => $"{s:N0} XP",
        "completion" => $"{s}%",
        _ => $"{s:N0} min",
    };
}
