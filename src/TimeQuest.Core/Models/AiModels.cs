namespace TimeQuest.Core.Models;

// AI scheduling shapes (supabase/README.md "AI schedules"). Property names map to the contract's snake_case
// fields through a snake_case JSON naming policy; enum-like values stay strings (exact contract values).

/// <summary>A local time range on one ISO weekday when the user can't train. End may be "24:00".</summary>
public sealed record BusyWindow(int Weekday, string Start, string End);

/// <summary>Usual bed and wake times, local "HH:MM" (may cross midnight).</summary>
public sealed record SleepWindow(string Bed, string Wake);

/// <summary>The onboarding questionnaire (OnboardingAnswers, functions/_shared/onboarding.ts).</summary>
public sealed record OnboardingAnswers(
    string MainGame,
    string Role,
    string CompetitiveLevel,
    string Goal,
    string? UpcomingEventDate,
    IReadOnlyList<int> AvailableMinutesPerDay,
    IReadOnlyList<BusyWindow> BusyWindows,
    IReadOnlyList<string> PreferredTimes,
    SleepWindow Sleep,
    string PhysicalActivityLevel,
    IReadOnlyList<string> ProblemAreas,
    string WeakestArea,
    string BreakPreference);

public static class AnswerOptions
{
    public static readonly IReadOnlyList<string> CompetitiveLevels = ["casual", "ranked", "collegiate", "semi_pro", "pro"];
    public static readonly IReadOnlyList<string> PreferredTimes = ["morning", "afternoon", "evening", "night"];
    public static readonly IReadOnlyList<string> ActivityLevels = ["none", "light", "moderate", "high"];
    public static readonly IReadOnlyList<string> ProblemAreas = ["wrists", "back", "neck", "eyes", "none"];
    public static readonly IReadOnlyList<string> WeakestAreas = ["mechanics", "game_sense", "consistency", "tilt", "communication"];
    public static readonly IReadOnlyList<string> BreakPreferences = ["short_frequent", "long_rare"];
    /// <summary>weekly_checkins.soreness_areas values.</summary>
    public static readonly IReadOnlyList<string> SorenessAreas = ["wrists", "hands", "back", "neck", "shoulders", "eyes", "other"];

    /// <summary>Sensible defaults so the questionnaire is mostly "Next, Next".</summary>
    public static OnboardingAnswers Defaults() => new(
        MainGame: "", Role: "", CompetitiveLevel: "ranked", Goal: "", UpcomingEventDate: null,
        AvailableMinutesPerDay: [120, 120, 120, 120, 90, 240, 180],
        BusyWindows: [],
        PreferredTimes: ["evening"],
        Sleep: new SleepWindow("23:30", "07:30"),
        PhysicalActivityLevel: "light",
        ProblemAreas: ["none"],
        WeakestArea: "mechanics",
        BreakPreference: "short_frequent");

    /// <summary>"semi_pro" -> "Semi pro", "game_sense" -> "Game sense".</summary>
    public static string Label(string value) =>
        value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..].Replace('_', ' ');
}

/// <summary>ProposedBlock. Initial proposals carry Rationale and GuidelineIds; adaptive previews carry Id (null = new).</summary>
public sealed record ProposedBlock(
    string Title,
    string Category,
    int Weekday,
    string StartTime,
    int DurationMin,
    string? Rationale = null,
    IReadOnlyList<string>? GuidelineIds = null,
    Guid? Id = null);

/// <summary>Before/after block of an adaptive Change.</summary>
public sealed record ChangeBlock(string Title, string Category, int Weekday, string StartTime, int DurationMin, Guid? Id = null);

/// <summary>Change (adaptive): Action is add | remove | modify.</summary>
public sealed record ProposalChange(
    string Action,
    Guid? BlockId,
    ChangeBlock? Before,
    ChangeBlock? After,
    string Reason,
    IReadOnlyList<string>? GuidelineIds = null);

public sealed record Guideline(string Id, string Statement, string Source);
