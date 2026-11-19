// Evidence-based guidelines the LLM must ground each generated block in.
// TODO before the pilot: a human must verify every statement and citation below against the original source.
// Statements are deliberately conservative paraphrases, not quotes.

export interface Guideline {
  id: string;
  statement: string;
  source: string;
}

export const GUIDELINES: readonly Guideline[] = [
  {
    id: "who_aerobic",
    statement:
      "Adults should do at least 150-300 minutes of moderate-intensity (or 75-150 minutes of vigorous) aerobic activity per week.",
    source:
      "WHO guidelines on physical activity and sedentary behaviour (2020); Bull FC et al., Br J Sports Med 2020;54:1451-1462",
  },
  {
    id: "who_strength",
    statement: "Adults should do muscle-strengthening activities on 2 or more days a week.",
    source:
      "WHO guidelines on physical activity and sedentary behaviour (2020); Bull FC et al., Br J Sports Med 2020;54:1451-1462",
  },
  {
    id: "who_sedentary",
    statement: "Limit time spent sedentary and replace it with physical activity of any intensity.",
    source:
      "WHO guidelines on physical activity and sedentary behaviour (2020); Bull FC et al., Br J Sports Med 2020;54:1451-1462",
  },
  {
    id: "sleep_7h",
    statement: "Adults should regularly sleep 7 or more hours per night.",
    source:
      "Watson NF et al., Recommended amount of sleep for a healthy adult: joint consensus statement of the AASM and SRS, Sleep 2015;38(6):843-844",
  },
  {
    id: "sleep_performance",
    statement:
      "In a small study of collegiate athletes, extending sleep was associated with faster reaction times and better accuracy.",
    source: "Mah CD et al., Sleep 2011;34(7):943-950",
  },
  {
    id: "screen_before_bed",
    statement:
      "Screen use in the evening, especially right before bed, is associated with later sleep and poorer sleep; plan a screen-free wind-down.",
    source: "Hale L, Guan S, Sleep Med Rev 2015;21:50-58; Chang AM et al., PNAS 2015;112(4):1232-1237",
  },
  {
    id: "eye_20_20_20",
    statement:
      "Commonly recommended for digital eye strain: every 20 minutes of screen use, look about 20 feet (6 m) away for about 20 seconds.",
    source: "American Optometric Association, computer vision syndrome guidance (20-20-20 rule)",
  },
  {
    id: "microbreaks",
    statement:
      "Additional short breaks from sustained computer work may reduce musculoskeletal discomfort, though the evidence quality is low.",
    source:
      "Luger T et al., Work-break schedules for preventing musculoskeletal symptoms, Cochrane Database Syst Rev 2019",
  },
  {
    id: "esports_health",
    statement:
      "Esports players commonly report eye fatigue, neck and back pain, and wrist or hand pain, and many get little physical activity; an integrated approach including regular exercise is recommended.",
    source:
      "DiFrancisco-Donoghue J et al., Managing the health of the eSport athlete: an integrated health management model, BMJ Open Sport Exerc Med 2019;5:e000467",
  },
  {
    id: "spaced_practice",
    statement:
      "Spreading practice across several sessions tends to give better retention than massing it into one long session (evidence mainly from learning tasks).",
    source:
      "Cepeda NJ et al., Distributed practice in verbal recall tasks: a meta-analysis, Psychol Bull 2006;132(3):354-380",
  },
  {
    id: "deliberate_practice",
    statement:
      "Skill improves most with focused, goal-directed practice on specific weaknesses with feedback; such practice is effortful, so sessions should be kept limited in length.",
    source: "Ericsson KA, Krampe RT, Tesch-Romer C, Psychol Rev 1993;100(3):363-406",
  },
  {
    id: "recovery_balance",
    statement:
      "Planned recovery (sleep, rest days, active recovery) should be balanced against training load to sustain performance and avoid overreaching.",
    source:
      "Kellmann M et al., Recovery and performance in sport: consensus statement, Int J Sports Physiol Perform 2018;13(2):240-245",
  },
];

export const GUIDELINE_IDS: readonly string[] = GUIDELINES.map((g) => g.id);

export function knownGuidelineIds(ids: unknown): string[] {
  if (!Array.isArray(ids)) return [];
  return [...new Set(ids.filter((id): id is string => typeof id === "string" && GUIDELINE_IDS.includes(id)))];
}
