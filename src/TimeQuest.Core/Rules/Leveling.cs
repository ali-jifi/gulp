namespace TimeQuest.Core.Rules;

public enum CosmeticSlot { Frame, Banner, Badge }

public sealed record Avatar(int Id, string Key, string Name);

public sealed record LevelProgress(int Level, int TotalXp, int LevelStartXp, int NextLevelXp)
{
    public int XpIntoLevel => TotalXp - LevelStartXp;
    public int XpToNextLevel => NextLevelXp - TotalXp;
    public int XpSpanOfLevel => NextLevelXp - LevelStartXp;
    /// <summary>0..1 progress through the current level, for the XP bar.</summary>
    public double Progress => (double)XpIntoLevel / XpSpanOfLevel;
}

public static class Leveling
{
    /// <summary>Cumulative XP needed to reach level n: 50 n (n - 1). Level 1 starts at 0.</summary>
    public static int XpForLevel(int level) =>
        level >= 1 ? 50 * level * (level - 1) : throw new ArgumentOutOfRangeException(nameof(level));

    public static int LevelFor(int totalXp)
    {
        if (totalXp <= 0) return 1;
        // Inverse of 50n(n-1); corrected below for floating-point error.
        var n = (int)((1 + Math.Sqrt(1 + totalXp / 12.5)) / 2);
        while (XpForLevel(n + 1) <= totalXp) n++;
        while (n > 1 && XpForLevel(n) > totalXp) n--;
        return n;
    }

    public static LevelProgress Progress(int totalXp)
    {
        totalXp = Math.Max(0, totalXp);
        var level = LevelFor(totalXp);
        return new LevelProgress(level, totalXp, XpForLevel(level), XpForLevel(level + 1));
    }

    public static int UnlockLevel(CosmeticSlot slot) => slot switch
    {
        CosmeticSlot.Frame => 2,
        CosmeticSlot.Banner => 4,
        CosmeticSlot.Badge => 6,
        _ => throw new ArgumentOutOfRangeException(nameof(slot)),
    };

    public static bool IsUnlocked(CosmeticSlot slot, int level) => level >= UnlockLevel(slot);

    public static IReadOnlyList<CosmeticSlot> UnlockedCosmetics(int level) =>
        Enum.GetValues<CosmeticSlot>().Where(s => IsUnlocked(s, level)).ToArray();

    /// <summary>The 6 base avatars; Profile.AvatarBase stores the Id (1..6).</summary>
    public static IReadOnlyList<Avatar> Avatars { get; } =
    [
        new(1, "striker", "Striker"),
        new(2, "tactician", "Tactician"),
        new(3, "sentinel", "Sentinel"),
        new(4, "ranger", "Ranger"),
        new(5, "mystic", "Mystic"),
        new(6, "vanguard", "Vanguard"),
    ];

    public static bool IsValidAvatar(int avatarId) => avatarId is >= 1 and <= 6;
}
