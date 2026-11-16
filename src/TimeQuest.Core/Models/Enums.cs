namespace TimeQuest.Core.Models;

public enum Category { Game, Mechanics, Review, Physical, Recovery }

public enum QuestStatus { Scheduled, Completed, Skipped, Missed }

public enum SkipReason { Sick, School, Rest, Other }

public enum XpKind { Quest, BalanceBonus, StreakBonus, Break }

public enum UserRole { Athlete, Coach }

public static class CategoryExtensions
{
    /// <summary>Game and Mechanics: continuous play that triggers health breaks.</summary>
    public static bool IsPlay(this Category c) => c is Category.Game or Category.Mechanics;

    /// <summary>Game, Mechanics and Review count toward the daily screen-time cap.</summary>
    public static bool CountsTowardScreenTime(this Category c) => c is Category.Game or Category.Mechanics or Category.Review;
}
