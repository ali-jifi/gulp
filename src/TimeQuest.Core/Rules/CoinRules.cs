using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

/// <summary>Coins = floor(total XP / 10) + the sum of coin events (grants positive, purchases negative).</summary>
public static class CoinRules
{
    public const int XpPerCoin = 10;
    public const int ChallengeWin = 40;
    public const int ChallengeTie = 15;
    public const int TeamGoal = 50;
    public const int TeamChallengeWin = 30;

    public static int Balance(int totalXp, IEnumerable<CoinEvent> events) =>
        Math.Max(0, totalXp) / XpPerCoin + events.Sum(e => e.Amount);

    public static bool CanAfford(int balance, int price) => price >= 0 && balance >= price;

    /// <summary>Coins for a settled head-to-head challenge: winner 40, loser 0, tie 15 each.</summary>
    public static int ChallengeReward(int myScore, int theirScore) =>
        myScore > theirScore ? ChallengeWin : myScore == theirScore ? ChallengeTie : 0;
}
