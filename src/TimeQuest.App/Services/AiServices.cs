using System.Globalization;
using Supabase.Postgrest;
using TimeQuest.App.Data;
using TimeQuest.Core.Models;
using static Supabase.Postgrest.Constants;

namespace TimeQuest.App.Services;

public sealed class AiScheduleService(SupabaseProvider supabase, LocalCache cache, EdgeFunctions functions)
    : CachedService(supabase, cache), IAiScheduleService
{
    public Task<GenerateScheduleResponse> GenerateAsync(OnboardingAnswers answers) => WriteAsync(async () =>
    {
        // The server saves the answers even when generation fails; keep a device copy for "edit answers" too.
        Cache.Put($"answers:{Uid}", answers);
        var res = await functions.PostAsync<GenerateScheduleResponse>("generate-schedule", new { answers }, EdgeFunctions.AiTimeout);
        GuidelineCatalog.Remember(res.Guidelines);
        return res;
    });

    public Task<ProposeAdaptationResponse> ProposeAdaptationAsync(DateOnly? weekStart) => WriteAsync(async () =>
    {
        object body = weekStart is { } w ? new { week_start = Iso(w) } : new { };
        var res = await functions.PostAsync<ProposeAdaptationResponse>("propose-adaptation", body, EdgeFunctions.AiTimeout);
        GuidelineCatalog.Remember(res.Guidelines);
        return res;
    });

    public Task<RespondProposalResponse> RespondAsync(Guid proposalId, bool accept, IReadOnlyList<int>? acceptedChangeIndexes) => WriteAsync(async () =>
    {
        var decision = accept ? "accept" : "reject";
        // accepted_change_indexes is only valid on adaptive proposals; omit it otherwise.
        object body = acceptedChangeIndexes is null
            ? new { proposal_id = proposalId, decision }
            : new { proposal_id = proposalId, decision, accepted_change_indexes = acceptedChangeIndexes };
        var res = await functions.PostAsync<RespondProposalResponse>("respond-proposal", body);
        if (accept) Cache.Put($"blocks:{Uid}", res.Blocks.Select(b => b.ToModel()).ToList());
        Cache.Remove($"proposal:{proposalId}");
        return res;
    });

    public async Task<WeeklyReview> GetWeeklyReviewAsync(DateOnly? weekStart)
    {
        var query = weekStart is { } w ? $"?week_start={Iso(w)}" : "";
        var key = $"review:{Uid}:{(weekStart is { } k ? Iso(k) : "last")}";
        return await ReadAsync(key, async () => (await functions.GetAsync<WeeklyReviewResponse>("weekly-review" + query)).Review, null!)
            ?? throw new OfflineException();
    }

    public async Task<OnboardingAnswers?> GetSavedAnswersAsync()
    {
        var uid = Uid;
        if (Supabase.IsConfigured && !Supabase.IsOffline && Supabase.Session is not null)
        {
            try
            {
                var row = (await Client.From<OnboardingAnswersRow>().Filter("user_id", Operator.Equals, uid.ToString()).Get()).Models.FirstOrDefault();
                if (row?.ToModel() is { } answers)
                {
                    Cache.Put($"answers:{uid}", answers);
                    return answers;
                }
            }
            catch (Exception ex) when (AuthService.IsNetworkError(ex))
            {
                Supabase.IsOffline = true;
            }
            catch (Exception ex)
            {
                Log.Error("Reading saved answers failed", ex);
            }
        }
        return Cache.Get<OnboardingAnswers>($"answers:{uid}");
    }

    public async Task<ProposalInfo?> GetProposalAsync(Guid proposalId)
    {
        var key = $"proposal:{proposalId}";
        if (Cache.Get<ProposalInfo>(key) is { Status: not "pending" } cached) return cached;
        return await ReadAsync<ProposalInfo?>(key, async () =>
            (await Client.From<ProposalRow>().Filter("id", Operator.Equals, proposalId.ToString()).Get()).Models.FirstOrDefault()?.ToInfo(), null);
    }

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

public sealed class TrackingService(SupabaseProvider supabase, LocalCache cache) : CachedService(supabase, cache), ITrackingService
{
    public Task<QuestFeedback?> GetFeedbackAsync(Guid questId) =>
        ReadAsync<QuestFeedback?>($"feedback:{questId}", async () =>
            (await Client.From<QuestFeedbackRow>().Filter("quest_id", Operator.Equals, questId.ToString()).Get()).Models.FirstOrDefault()?.ToModel(), null);

    public Task<QuestFeedback> SaveFeedbackAsync(QuestFeedback f) => WriteAsync(async () =>
    {
        var row = new QuestFeedbackRow
        {
            QuestId = f.QuestId, UserId = Uid, Effort = DbEnum.ToDb(f.Effort), Energy = f.Energy, Performance = f.Performance,
            Note = string.IsNullOrWhiteSpace(f.Note) ? null : f.Note.Trim(),
        };
        var res = await Client.From<QuestFeedbackRow>().Upsert(row, With("quest_id"));
        var saved = res.Model?.ToModel() ?? f;
        Cache.Put($"feedback:{f.QuestId}", saved);
        return saved;
    });

    public Task<SleepLog?> GetSleepLogAsync(DateOnly localDate)
    {
        var uid = Uid;
        return ReadAsync<SleepLog?>($"sleep:{uid}:{Iso(localDate)}", async () =>
            (await Client.From<SleepLogRow>().Filter("user_id", Operator.Equals, uid.ToString())
                .Filter("local_date", Operator.Equals, Iso(localDate)).Get()).Models.FirstOrDefault()?.ToModel(), null);
    }

    public Task<SleepLog> SaveSleepLogAsync(SleepLog log) => WriteAsync(async () =>
    {
        var row = new SleepLogRow { UserId = Uid, LocalDate = Iso(log.LocalDate), BedAt = log.BedAt, WakeAt = log.WakeAt, Quality = log.Quality };
        var res = await Client.From<SleepLogRow>().Upsert(row, With("user_id,local_date"));
        var saved = res.Model?.ToModel() ?? log;
        Cache.Put($"sleep:{Uid}:{Iso(log.LocalDate)}", saved);
        return saved;
    });

    public Task<WeeklyCheckin?> GetCheckinAsync(DateOnly weekStart)
    {
        var uid = Uid;
        return ReadAsync<WeeklyCheckin?>($"checkin:{uid}:{Iso(weekStart)}", async () =>
            (await Client.From<WeeklyCheckinRow>().Filter("user_id", Operator.Equals, uid.ToString())
                .Filter("week_start", Operator.Equals, Iso(weekStart)).Get()).Models.FirstOrDefault()?.ToModel(), null);
    }

    public Task<WeeklyCheckin> SaveCheckinAsync(WeeklyCheckin c) => WriteAsync(async () =>
    {
        var row = new WeeklyCheckinRow
        {
            UserId = Uid, WeekStart = Iso(c.WeekStart), Fatigue = c.Fatigue, Soreness = c.Soreness,
            SorenessAreas = c.SorenessAreas.Distinct().ToList(), Satisfaction = c.Satisfaction,
        };
        var res = await Client.From<WeeklyCheckinRow>().Upsert(row, With("user_id,week_start"));
        var saved = res.Model?.ToModel() ?? c;
        Cache.Put($"checkin:{Uid}:{Iso(c.WeekStart)}", saved);
        return saved;
    });

    private static QueryOptions With(string onConflict) => new() { Returning = QueryOptions.ReturnType.Representation, OnConflict = onConflict };

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
