using System.Collections.Concurrent;
using TimeQuest.Core.Models;

namespace TimeQuest.App.Data;

/// <summary>
/// Guideline text by id. Proposal responses carry the cited guidelines, but stored proposals (schedule_proposals) only keep
/// guideline ids, so blocks opened later (quest detail) resolve ids here: guidelines seen in responses win, the built-in
/// copy of functions/_shared/guidelines.ts is the fallback.
/// </summary>
public static class GuidelineCatalog
{
    private static readonly ConcurrentDictionary<string, Guideline> Seen = new();

    private const string Who = "WHO guidelines on physical activity and sedentary behaviour (2020); Bull FC et al., Br J Sports Med 2020;54:1451-1462";

    private static readonly IReadOnlyDictionary<string, Guideline> BuiltIn = new Guideline[]
    {
        new("who_aerobic", "Adults should do at least 150-300 minutes of moderate-intensity (or 75-150 minutes of vigorous) aerobic activity per week.", Who),
        new("who_strength", "Adults should do muscle-strengthening activities on 2 or more days a week.", Who),
        new("who_sedentary", "Limit time spent sedentary and replace it with physical activity of any intensity.", Who),
        new("sleep_7h", "Adults should regularly sleep 7 or more hours per night.",
            "Watson NF et al., Recommended amount of sleep for a healthy adult: joint consensus statement of the AASM and SRS, Sleep 2015;38(6):843-844"),
        new("sleep_performance", "In a small study of collegiate athletes, extending sleep was associated with faster reaction times and better accuracy.",
            "Mah CD et al., Sleep 2011;34(7):943-950"),
        new("screen_before_bed", "Screen use in the evening, especially right before bed, is associated with later sleep and poorer sleep; plan a screen-free wind-down.",
            "Hale L, Guan S, Sleep Med Rev 2015;21:50-58; Chang AM et al., PNAS 2015;112(4):1232-1237"),
        new("eye_20_20_20", "Commonly recommended for digital eye strain: every 20 minutes of screen use, look about 20 feet (6 m) away for about 20 seconds.",
            "American Optometric Association, computer vision syndrome guidance (20-20-20 rule)"),
        new("microbreaks", "Additional short breaks from sustained computer work may reduce musculoskeletal discomfort, though the evidence quality is low.",
            "Luger T et al., Work-break schedules for preventing musculoskeletal symptoms, Cochrane Database Syst Rev 2019"),
        new("esports_health", "Esports players commonly report eye fatigue, neck and back pain, and wrist or hand pain, and many get little physical activity; an integrated approach including regular exercise is recommended.",
            "DiFrancisco-Donoghue J et al., Managing the health of the eSport athlete: an integrated health management model, BMJ Open Sport Exerc Med 2019;5:e000467"),
        new("spaced_practice", "Spreading practice across several sessions tends to give better retention than massing it into one long session (evidence mainly from learning tasks).",
            "Cepeda NJ et al., Distributed practice in verbal recall tasks: a meta-analysis, Psychol Bull 2006;132(3):354-380"),
        new("deliberate_practice", "Skill improves most with focused, goal-directed practice on specific weaknesses with feedback; such practice is effortful, so sessions should be kept limited in length.",
            "Ericsson KA, Krampe RT, Tesch-Romer C, Psychol Rev 1993;100(3):363-406"),
        new("recovery_balance", "Planned recovery (sleep, rest days, active recovery) should be balanced against training load to sustain performance and avoid overreaching.",
            "Kellmann M et al., Recovery and performance in sport: consensus statement, Int J Sports Physiol Perform 2018;13(2):240-245"),
    }.ToDictionary(g => g.Id);

    public static void Remember(IEnumerable<Guideline>? guidelines)
    {
        foreach (var g in guidelines ?? []) Seen[g.Id] = g;
    }

    public static IReadOnlyList<Guideline> Resolve(IEnumerable<string>? ids) =>
        (ids ?? []).Distinct().Select(id => Seen.TryGetValue(id, out var g) ? g : BuiltIn.TryGetValue(id, out var b) ? b : null)
            .OfType<Guideline>().ToList();
}
