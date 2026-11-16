using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

public sealed record XpPreview(int BaseXp, int StreakBonusXp, int BalanceBonusXp, int Total, bool Capped)
{
    public int Uncapped => BaseXp + StreakBonusXp + BalanceBonusXp;
}

/// <summary>Client-side XP preview. The server (complete-quest) is authoritative.</summary>
public static class XpCalculator
{
    public const int RecoveryFlatXp = 5;
    public const int BreakAckXp = 5;
    public const int BalanceBonusXp = 20;
    public const int DailyCap = 250;
    public const int StreakStepPercent = 10;
    public const int StreakCapPercent = 30;

    public static int RatePer30Min(Category category) => category switch
    {
        Category.Physical => 15,
        Category.Mechanics => 12,
        Category.Review => 12,
        Category.Game => 10,
        Category.Recovery => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };

    /// <summary>Rate prorated by duration, rounded half up; Recovery is a flat 5.</summary>
    public static int BaseQuestXp(Category category, int durationMin)
    {
        if (category == Category.Recovery) return RecoveryFlatXp;
        return (int)Math.Round(RatePer30Min(category) * Math.Max(0, durationMin) / 30.0, MidpointRounding.AwayFromZero);
    }

    /// <summary>+10% per full 7-day streak, capped at +30%.</summary>
    public static int StreakBonusPercent(int streakDays) => Math.Min(Math.Max(0, streakDays) / 7 * StreakStepPercent, StreakCapPercent);

    public static int StreakBonusXp(int baseXp, int streakDays) =>
        (int)Math.Round(baseXp * StreakBonusPercent(streakDays) / 100.0, MidpointRounding.AwayFromZero);

    /// <summary>True if completing a quest of <paramref name="category"/> newly earns the balance bonus today.</summary>
    public static bool EarnsBalanceBonus(Category category, IEnumerable<Category> completedToday, bool alreadyAwardedToday = false)
    {
        if (alreadyAwardedToday) return false;
        var done = completedToday.Append(category).ToList();
        return done.Any(c => c.IsPlay()) && done.Contains(Category.Physical);
    }

    /// <summary>Amount of <paramref name="amount"/> still allowed under the daily cap.</summary>
    public static int ApplyDailyCap(int amount, int xpEarnedToday) => Math.Clamp(amount, 0, Math.Max(0, DailyCap - xpEarnedToday));

    public static XpPreview Preview(Category category, int durationMin, int streakDays, int xpEarnedToday, bool earnsBalanceBonus)
    {
        var baseXp = BaseQuestXp(category, durationMin);
        var streak = StreakBonusXp(baseXp, streakDays);
        var balance = earnsBalanceBonus ? BalanceBonusXp : 0;
        var uncapped = baseXp + streak + balance;
        var total = ApplyDailyCap(uncapped, xpEarnedToday);
        return new XpPreview(baseXp, streak, balance, total, total < uncapped);
    }
}
