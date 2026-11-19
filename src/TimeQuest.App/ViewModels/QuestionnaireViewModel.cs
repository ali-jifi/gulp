using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.ViewModels;

public sealed partial class DayMinutes(int weekday, double minutes) : ObservableObject
{
    public int Weekday { get; } = weekday;
    public string Label { get; } = IsoWeekday.ToDayOfWeek(weekday).ToString()[..3];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text))]
    public partial double Minutes { get; set; } = minutes;

    public string Text => Minutes == 0 ? "off" : Minutes % 60 == 0 ? $"{Minutes / 60:0} h" : $"{(int)Minutes / 60} h {Minutes % 60:00}";
}

/// <summary>One busy window row. Times are indexes into the 15-minute lists (StartIndex * 15 min, (EndIndex + 1) * 15 min).</summary>
public sealed partial class BusyRow : ObservableObject
{
    [ObservableProperty] public partial int DayIndex { get; set; }
    [ObservableProperty] public partial int StartIndex { get; set; } = 36;
    [ObservableProperty] public partial int EndIndex { get; set; } = 59;

    public int StartMinute => StartIndex * 15;
    public int EndMinute => (EndIndex + 1) * 15;
}

/// <summary>Editable state of the onboarding questionnaire (OnboardingAnswers), shared by onboarding and "Retake questionnaire".</summary>
public sealed partial class QuestionnaireViewModel : ObservableObject
{
    public static IReadOnlyList<string> DayNames { get; } = Enumerable.Range(1, 7).Select(d => IsoWeekday.ToDayOfWeek(d).ToString()).ToList();
    public static IReadOnlyList<string> Levels { get; } = AnswerOptions.CompetitiveLevels.Select(AnswerOptions.Label).ToList();
    public static IReadOnlyList<string> Activity { get; } = ["None", "Light (walks, casual sport)", "Moderate (2-3 workouts a week)", "High (training most days)"];
    public static IReadOnlyList<string> Weakest { get; } = AnswerOptions.WeakestAreas.Select(AnswerOptions.Label).ToList();
    public static IReadOnlyList<string> Breaks { get; } = ["Short and frequent", "Longer but rarer"];
    /// <summary>"00:00".."23:45" (start times) and "00:15".."24:00" (end times), 15-minute steps.</summary>
    public static IReadOnlyList<string> Times { get; } = Enumerable.Range(0, 96).Select(i => AnswersValidator.FormatHm(i * 15)).ToList();
    public static IReadOnlyList<string> EndTimes { get; } = Enumerable.Range(1, 96).Select(i => AnswersValidator.FormatHm(i * 15)).ToList();

    public ObservableCollection<DayMinutes> Days { get; } = [];
    public ObservableCollection<BusyRow> Busy { get; } = [];

    [ObservableProperty] public partial string MainGame { get; set; } = "";
    [ObservableProperty] public partial string Role { get; set; } = "";
    [ObservableProperty] public partial int LevelIndex { get; set; }
    [ObservableProperty] public partial string Goal { get; set; } = "";
    [ObservableProperty] public partial DateTimeOffset? EventDate { get; set; }
    [ObservableProperty] public partial bool Morning { get; set; }
    [ObservableProperty] public partial bool Afternoon { get; set; }
    [ObservableProperty] public partial bool Evening { get; set; }
    [ObservableProperty] public partial bool Night { get; set; }
    [ObservableProperty] public partial int BedIndex { get; set; }
    [ObservableProperty] public partial int WakeIndex { get; set; }
    [ObservableProperty] public partial int ActivityIndex { get; set; }
    [ObservableProperty] public partial bool Wrists { get; set; }
    [ObservableProperty] public partial bool Back { get; set; }
    [ObservableProperty] public partial bool Neck { get; set; }
    [ObservableProperty] public partial bool Eyes { get; set; }
    [ObservableProperty] public partial int WeakestIndex { get; set; }
    [ObservableProperty] public partial int BreakIndex { get; set; }

    public QuestionnaireViewModel() => Load(AnswerOptions.Defaults());

    public void Load(OnboardingAnswers a)
    {
        MainGame = a.MainGame;
        Role = a.Role;
        LevelIndex = Math.Max(0, IndexOf(AnswerOptions.CompetitiveLevels, a.CompetitiveLevel));
        Goal = a.Goal;
        EventDate = DateOnly.TryParseExact(a.UpcomingEventDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue)) : null;
        Days.Clear();
        for (var i = 0; i < 7; i++) Days.Add(new DayMinutes(i + 1, i < a.AvailableMinutesPerDay.Count ? a.AvailableMinutesPerDay[i] : 0));
        Busy.Clear();
        foreach (var w in a.BusyWindows)
            Busy.Add(new BusyRow { DayIndex = w.Weekday - 1, StartIndex = Slot(w.Start), EndIndex = Math.Max(0, (AnswersValidator.ParseHm(w.End, allow24: true) ?? 15) / 15 - 1) });
        Morning = a.PreferredTimes.Contains("morning");
        Afternoon = a.PreferredTimes.Contains("afternoon");
        Evening = a.PreferredTimes.Contains("evening");
        Night = a.PreferredTimes.Contains("night");
        BedIndex = Slot(a.Sleep.Bed);
        WakeIndex = Slot(a.Sleep.Wake);
        ActivityIndex = Math.Max(0, IndexOf(AnswerOptions.ActivityLevels, a.PhysicalActivityLevel));
        Wrists = a.ProblemAreas.Contains("wrists");
        Back = a.ProblemAreas.Contains("back");
        Neck = a.ProblemAreas.Contains("neck");
        Eyes = a.ProblemAreas.Contains("eyes");
        WeakestIndex = Math.Max(0, IndexOf(AnswerOptions.WeakestAreas, a.WeakestArea));
        BreakIndex = Math.Max(0, IndexOf(AnswerOptions.BreakPreferences, a.BreakPreference));
    }

    public OnboardingAnswers Build()
    {
        var preferred = new List<string>();
        if (Morning) preferred.Add("morning");
        if (Afternoon) preferred.Add("afternoon");
        if (Evening) preferred.Add("evening");
        if (Night) preferred.Add("night");
        var problems = new List<string>();
        if (Wrists) problems.Add("wrists");
        if (Back) problems.Add("back");
        if (Neck) problems.Add("neck");
        if (Eyes) problems.Add("eyes");
        if (problems.Count == 0) problems.Add("none");

        return AnswersValidator.Normalize(new OnboardingAnswers(
            MainGame, Role, AnswerOptions.CompetitiveLevels[Math.Clamp(LevelIndex, 0, 4)], Goal,
            EventDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Days.Select(d => (int)Math.Round(d.Minutes)).ToList(),
            Busy.Select(b => new BusyWindow(b.DayIndex + 1, AnswersValidator.FormatHm(b.StartMinute), AnswersValidator.FormatHm(b.EndMinute))).ToList(),
            preferred,
            new SleepWindow(Times[Math.Clamp(BedIndex, 0, 95)], Times[Math.Clamp(WakeIndex, 0, 95)]),
            AnswerOptions.ActivityLevels[Math.Clamp(ActivityIndex, 0, 3)],
            problems,
            AnswerOptions.WeakestAreas[Math.Clamp(WeakestIndex, 0, 4)],
            AnswerOptions.BreakPreferences[Math.Clamp(BreakIndex, 0, 1)]));
    }

    /// <summary>Problems on the first page (game, role, goal), checked before moving on.</summary>
    public string? FirstPageProblem() =>
        string.IsNullOrWhiteSpace(MainGame) ? "Enter the game you play most."
        : string.IsNullOrWhiteSpace(Role) ? "Enter your role (or \"flex\")."
        : string.IsNullOrWhiteSpace(Goal) ? "Write a short goal, e.g. \"Reach Diamond by March\"."
        : null;

    public IReadOnlyList<string> Validate() => AnswersValidator.Validate(Build());

    /// <summary>A busy window from <paramref name="startMinute"/> to <paramref name="endMinute"/> (15-minute steps).</summary>
    public void AddBusy(int dayIndex, int startMinute = 9 * 60, int endMinute = 15 * 60) =>
        Busy.Add(new BusyRow { DayIndex = dayIndex, StartIndex = startMinute / 15, EndIndex = endMinute / 15 - 1 });

    /// <summary>Quick fill: school or work hours Monday to Friday.</summary>
    public void AddWeekdayHours()
    {
        for (var d = 0; d < 5; d++) AddBusy(d);
    }

    private static int IndexOf(IReadOnlyList<string> list, string value) => list.ToList().IndexOf(value);

    private static int Slot(string hm) => Math.Clamp((AnswersValidator.ParseHm(hm) ?? 0) / 15, 0, 95);
}
