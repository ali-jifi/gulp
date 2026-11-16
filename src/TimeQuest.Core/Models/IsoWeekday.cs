namespace TimeQuest.Core.Models;

/// <summary>ISO weekday numbers as stored in the database: 1 = Monday ... 7 = Sunday.</summary>
public static class IsoWeekday
{
    public const int Monday = 1;
    public const int Sunday = 7;

    public static bool IsValid(int weekday) => weekday is >= Monday and <= Sunday;

    public static DayOfWeek ToDayOfWeek(int weekday) =>
        IsValid(weekday) ? (DayOfWeek)(weekday % 7) : throw new ArgumentOutOfRangeException(nameof(weekday));

    public static int FromDayOfWeek(DayOfWeek day) => day == DayOfWeek.Sunday ? 7 : (int)day;

    public static int Of(DateOnly date) => FromDayOfWeek(date.DayOfWeek);

    public static int Of(DateTime date) => FromDayOfWeek(date.DayOfWeek);
}
