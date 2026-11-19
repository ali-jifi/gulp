using System.Globalization;
using TimeQuest.Core.Models;

namespace TimeQuest.Core.Rules;

/// <summary>Client-side mirror of the server's questionnaire validation (functions/_shared/onboarding.ts parseAnswers).</summary>
public static class AnswersValidator
{
    public const int MaxBusyWindows = 70;

    /// <summary>Trims text, drops "none" when combined with real problem areas, de-duplicates lists.</summary>
    public static OnboardingAnswers Normalize(OnboardingAnswers a)
    {
        var problems = a.ProblemAreas.Distinct().ToList();
        if (problems.Count > 1) problems.Remove("none");
        return a with
        {
            MainGame = a.MainGame.Trim(),
            Role = a.Role.Trim(),
            Goal = a.Goal.Trim(),
            PreferredTimes = a.PreferredTimes.Distinct().ToList(),
            ProblemAreas = problems,
        };
    }

    /// <summary>User-facing problems; empty when the answers would pass the server's validation.</summary>
    public static IReadOnlyList<string> Validate(OnboardingAnswers a)
    {
        var errors = new List<string>();
        void Text(string value, string name, int max)
        {
            var len = value.Trim().Length;
            if (len == 0) errors.Add($"Enter your {name}.");
            else if (len > max) errors.Add($"Keep your {name} under {max + 1} characters.");
        }
        void OneOf(string value, IReadOnlyList<string> allowed, string name)
        {
            if (!allowed.Contains(value)) errors.Add($"Pick your {name}.");
        }

        Text(a.MainGame, "main game", 60);
        Text(a.Role, "role", 40);
        OneOf(a.CompetitiveLevel, AnswerOptions.CompetitiveLevels, "competitive level");
        Text(a.Goal, "goal", 300);
        if (a.UpcomingEventDate is { } d && !DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            errors.Add("The event date isn't a valid date.");

        if (a.AvailableMinutesPerDay.Count != 7 || a.AvailableMinutesPerDay.Any(m => m is < 0 or > 1440))
            errors.Add("Available time must be 0 to 24 hours for each day.");
        else if (a.AvailableMinutesPerDay.Sum() < 60)
            errors.Add("Give yourself at least an hour of training time in the week.");

        if (a.BusyWindows.Count > MaxBusyWindows) errors.Add($"Use at most {MaxBusyWindows} busy windows.");
        for (var i = 0; i < a.BusyWindows.Count; i++)
        {
            var w = a.BusyWindows[i];
            var s = ParseHm(w.Start);
            var e = ParseHm(w.End, allow24: true);
            if (w.Weekday is < 1 or > 7 || s is null || e is null || e <= s)
                errors.Add($"Busy window {i + 1} must end after it starts.");
        }

        if (a.PreferredTimes.Any(t => !AnswerOptions.PreferredTimes.Contains(t))) errors.Add("Pick valid preferred times.");
        var bed = ParseHm(a.Sleep.Bed);
        var wake = ParseHm(a.Sleep.Wake);
        if (bed is null || wake is null || bed == wake) errors.Add("Bed and wake times must be different.");
        OneOf(a.PhysicalActivityLevel, AnswerOptions.ActivityLevels, "activity level");
        if (a.ProblemAreas.Any(p => !AnswerOptions.ProblemAreas.Contains(p))) errors.Add("Pick valid problem areas.");
        OneOf(a.WeakestArea, AnswerOptions.WeakestAreas, "weakest area");
        OneOf(a.BreakPreference, AnswerOptions.BreakPreferences, "break preference");
        return errors;
    }

    /// <summary>"HH:MM" (optionally ":00") to minutes since midnight; "24:00" only with <paramref name="allow24"/>.</summary>
    public static int? ParseHm(string? s, bool allow24 = false)
    {
        if (s is null) return null;
        if (s.Length == 8 && s.EndsWith(":00", StringComparison.Ordinal)) s = s[..5];
        if (s.Length != 5 || s[2] != ':' || !int.TryParse(s.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            || !int.TryParse(s.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var m) || m > 59)
            return null;
        if (allow24 && h == 24 && m == 0) return 1440;
        return h > 23 ? null : h * 60 + m;
    }

    public static string FormatHm(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    public static string FormatHm(TimeOnly t) => FormatHm(t.Hour * 60 + t.Minute);
}
