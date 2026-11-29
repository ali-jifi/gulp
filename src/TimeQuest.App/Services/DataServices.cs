using Supabase.Postgrest;
using TimeQuest.App.Data;
using TimeQuest.Core.Models;
using static Supabase.Postgrest.Constants;

namespace TimeQuest.App.Services;

/// <summary>Remote read with cache write-through; falls back to the cache (and offline mode) on network errors.</summary>
public abstract class CachedService(SupabaseProvider supabase, LocalCache cache)
{
    protected SupabaseProvider Supabase => supabase;
    protected LocalCache Cache => cache;
    protected Guid Uid => supabase.RequireUser();
    protected Supabase.Client Client => supabase.Client;

    protected async Task<T> ReadAsync<T>(string key, Func<Task<T>> remote, T fallback)
    {
        if (supabase.IsConfigured && !supabase.IsOffline && supabase.Session is not null)
        {
            try
            {
                var value = await remote();
                cache.Put(key, value);
                return value;
            }
            catch (Exception ex) when (AuthService.IsNetworkError(ex))
            {
                Log.Info($"Read {key} failed, using cache: {ex.Message}");
                supabase.IsOffline = true;
            }
        }
        return cache.Get<T>(key) ?? fallback;
    }

    protected async Task<T> WriteAsync<T>(Func<Task<T>> remote)
    {
        supabase.RequireOnline();
        try
        {
            return await remote();
        }
        catch (Exception ex) when (AuthService.IsNetworkError(ex))
        {
            supabase.IsOffline = true;
            throw new OfflineException();
        }
    }
}

public sealed class ProfileService(SupabaseProvider supabase, LocalCache cache, EdgeFunctions functions)
    : CachedService(supabase, cache), IProfileService
{
    public async Task<Profile> GetProfileAsync()
    {
        var uid = Uid;
        return await ReadAsync($"profile:{uid}", async () =>
            (await Client.From<ProfileRow>().Filter("id", Operator.Equals, uid.ToString()).Single())?.ToModel()
            ?? throw new InvalidOperationException("Profile not found."), null!)
            ?? throw new OfflineException();
    }

    /// <summary>
    /// Writes only the user-editable columns: role and equipped_* are server-only (role changes go through
    /// team-action set_account_role), so a role change in <paramref name="profile"/> is not sent.
    /// </summary>
    public Task<Profile> UpdateProfileAsync(Profile profile) => WriteAsync(async () =>
    {
        var row = ProfileRow.From(profile);
        var res = await Client.From<ProfileRow>().Filter("id", Operator.Equals, profile.Id.ToString())
            .Set(r => r.DisplayName, row.DisplayName).Set(r => r.Timezone, row.Timezone).Set(r => r.AvatarBase, row.AvatarBase)
            .Set(r => r.BreakEveryMin, row.BreakEveryMin).Set(r => r.BreakLenMin, row.BreakLenMin)
            .Set(r => r.DailyScreenCapMin, row.DailyScreenCapMin).Set(r => r.ReminderLeadMin, row.ReminderLeadMin)
            .Update(new QueryOptions { Returning = QueryOptions.ReturnType.Representation });
        var updated = res.Model?.ToModel() ?? profile;
        Cache.Put($"profile:{updated.Id}", updated);
        return updated;
    });

    public Task<Stats> GetStatsAsync() =>
        ReadAsync($"stats:{Uid}", async () =>
        {
            var res = await functions.GetAsync<MyStatsResponse>("my-stats");
            if (res.Card is not null) Cache.Put($"card:{Uid}", res.Card);
            return res.Stats;
        }, Stats.Empty);

    public PlayerCard? CachedCard() => Supabase.UserId is { } uid ? Cache.Get<PlayerCard>($"card:{uid}") : null;

    public async Task<IReadOnlyList<XpEvent>> GetXpHistoryAsync(int limit = 50)
    {
        var uid = Uid;
        return await ReadAsync<List<XpEvent>>($"xp:{uid}", async () =>
            (await Client.From<XpEventRow>().Filter("user_id", Operator.Equals, uid.ToString())
                .Order("created_at", Ordering.Descending).Limit(limit).Get()).Models.Select(r => r.ToModel()).ToList(), []);
    }
}

public sealed class ScheduleService(SupabaseProvider supabase, LocalCache cache) : CachedService(supabase, cache), IScheduleService
{
    public async Task<IReadOnlyList<ScheduleBlock>> GetBlocksAsync()
    {
        var uid = Uid;
        return await ReadAsync<List<ScheduleBlock>>($"blocks:{uid}", async () =>
            (await Client.From<BlockRow>().Filter("user_id", Operator.Equals, uid.ToString()).Filter("active", Operator.Equals, "true").Get())
                .Models.Select(r => r.ToModel()).ToList(), []);
    }

    public Task<ScheduleBlock> CreateBlockAsync(ScheduleBlock draft) => WriteAsync(async () =>
    {
        var row = BlockRow.From(draft with { UserId = Uid, AssignedBy = null });
        var res = await Client.From<BlockRow>().Insert(row, new QueryOptions { Returning = QueryOptions.ReturnType.Representation });
        var created = res.Model!.ToModel();
        UpdateCache(list => list.Add(created));
        return created;
    });

    public Task<ScheduleBlock> UpdateBlockAsync(ScheduleBlock block) => WriteAsync(async () =>
    {
        if (block.IsAssigned) throw new InvalidOperationException("Coach-assigned blocks can't be edited.");
        var res = await Client.From<BlockRow>().Update(BlockRow.From(block), new QueryOptions { Returning = QueryOptions.ReturnType.Representation });
        var updated = res.Model?.ToModel() ?? block;
        UpdateCache(list => { list.RemoveAll(b => b.Id == updated.Id); list.Add(updated); });
        return updated;
    });

    public Task DeleteBlockAsync(Guid blockId) => WriteAsync(async () =>
    {
        await Client.From<BlockRow>().Filter("id", Operator.Equals, blockId.ToString()).Delete();
        UpdateCache(list => list.RemoveAll(b => b.Id == blockId));
        return true;
    });

    private void UpdateCache(Action<List<ScheduleBlock>> change)
    {
        var key = $"blocks:{Uid}";
        var list = Cache.Get<List<ScheduleBlock>>(key) ?? [];
        change(list);
        Cache.Put(key, list);
    }
}

public sealed class QuestService(SupabaseProvider supabase, LocalCache cache, EdgeFunctions functions)
    : CachedService(supabase, cache), IQuestService
{
    public async Task<IReadOnlyList<QuestInstance>> GetQuestsAsync(DateTimeOffset from, DateTimeOffset to)
    {
        var uid = Uid;
        var key = $"quests:{uid}";
        var online = Supabase.IsConfigured && !Supabase.IsOffline;
        var list = await ReadAsync<List<QuestInstance>>(key + ":last", async () =>
        {
            var rows = (await Client.From<QuestRow>()
                .Filter("user_id", Operator.Equals, uid.ToString())
                .Filter("starts_at", Operator.GreaterThanOrEqual, from.UtcDateTime.ToString("O"))
                .Filter("starts_at", Operator.LessThan, to.UtcDateTime.ToString("O"))
                .Order("starts_at", Ordering.Ascending).Get()).Models.Select(r => r.ToModel()).ToList();
            Merge(key, rows, from, to);
            return rows;
        }, []);
        // Offline (or the remote read just failed): serve the merged cache window.
        if (!online || Supabase.IsOffline)
            list = (Cache.Get<List<QuestInstance>>(key) ?? []).Where(q => q.StartsAt >= from && q.StartsAt < to).OrderBy(q => q.StartsAt).ToList();
        return list;
    }

    public async Task<QuestInstance?> GetQuestAsync(Guid questId)
    {
        if (!Supabase.IsOffline && Supabase.Session is not null)
        {
            try
            {
                var row = await Client.From<QuestRow>().Filter("id", Operator.Equals, questId.ToString()).Single();
                if (row is not null) return Upsert(row.ToModel());
            }
            catch (Exception ex) when (AuthService.IsNetworkError(ex))
            {
                Supabase.IsOffline = true;
            }
        }
        return (Cache.Get<List<QuestInstance>>($"quests:{Uid}") ?? []).FirstOrDefault(q => q.Id == questId);
    }

    public Task<CompleteQuestResponse> CompleteAsync(Guid questId) => WriteAsync(async () =>
    {
        var res = await functions.PostAsync<CompleteQuestResponse>("complete-quest", new { quest_id = questId });
        Upsert(res.Quest.ToModel());
        Cache.Put($"stats:{Uid}", res.Stats);
        return res;
    });

    public Task<QuestInstance> SkipAsync(Guid questId, SkipReason reason) => WriteAsync(async () =>
    {
        var res = await functions.PostAsync<SkipQuestResponse>("skip-quest", new { quest_id = questId, reason = DbEnum.ToDb(reason) });
        return Upsert(res.Quest.ToModel());
    });

    public Task<AckBreakResponse> AckBreakAsync(Guid questId) => WriteAsync(async () =>
    {
        var res = await functions.PostAsync<AckBreakResponse>("ack-break", new { quest_id = questId });
        Cache.Put($"stats:{Uid}", res.Stats);
        return res;
    });

    private void Merge(string key, List<QuestInstance> fresh, DateTimeOffset from, DateTimeOffset to)
    {
        var horizon = DateTimeOffset.UtcNow.AddDays(-21);
        var merged = (Cache.Get<List<QuestInstance>>(key) ?? [])
            .Where(q => (q.StartsAt < from || q.StartsAt >= to) && q.StartsAt >= horizon)
            .Concat(fresh).OrderBy(q => q.StartsAt).ToList();
        Cache.Put(key, merged);
    }

    private QuestInstance Upsert(QuestInstance quest)
    {
        var key = $"quests:{Uid}";
        var list = Cache.Get<List<QuestInstance>>(key) ?? [];
        list.RemoveAll(q => q.Id == quest.Id);
        list.Add(quest);
        Cache.Put(key, list.OrderBy(q => q.StartsAt).ToList());
        return quest;
    }
}

public sealed class TeamService(SupabaseProvider supabase, LocalCache cache, EdgeFunctions functions)
    : CachedService(supabase, cache), ITeamService
{
    public async Task<TeamInfo?> GetMyTeamAsync()
    {
        var uid = Uid;
        return await ReadAsync<TeamInfo?>($"team:{uid}", async () =>
        {
            var row = (await Client.From<TeamRow>().Get()).Models.FirstOrDefault();
            return row is null ? null : new TeamInfo(row.Id, row.Name, row.CoachId, row.InviteCode, row.CoachId == uid);
        }, null);
    }

    public async Task<IReadOnlyList<TeamMemberInfo>> GetDirectoryAsync() =>
        await ReadAsync<List<TeamMemberInfo>>($"directory:{Uid}", async () =>
            (await Client.From<TeamDirectoryRow>().Get()).Models
                .Select(r => new TeamMemberInfo(r.UserId, r.DisplayName, r.AvatarBase, r.IsCoach)).ToList(), []);

    public Task<TeamInfo> CreateTeamAsync(string name) => WriteAsync(async () =>
    {
        var t = (await functions.PostAsync<CreateTeamResponse>("create-team", new { name = name.Trim() })).Team;
        var info = new TeamInfo(t.Id, t.Name, t.CoachId ?? Uid, t.InviteCode ?? "", true);
        Cache.Put($"team:{Uid}", info);
        return info;
    });

    public Task<TeamInfo> JoinTeamAsync(string inviteCode) => WriteAsync(async () =>
    {
        var t = (await functions.PostAsync<JoinTeamResponse>("join-team", new { invite_code = inviteCode.Trim() })).Team;
        var info = new TeamInfo(t.Id, t.Name, t.CoachId ?? Guid.Empty, "", false);
        Cache.Put($"team:{Uid}", info);
        return info;
    });

    public Task<LeaderboardResponse> GetLeaderboardAsync() =>
        ReadAsync($"leaderboard:{Uid}", () => functions.GetAsync<LeaderboardResponse>("leaderboard"), new LeaderboardResponse(new TeamJson(Guid.Empty, ""), []));

    public Task<TeamWeekResponse> GetTeamWeekAsync() =>
        ReadAsync($"teamweek:{Uid}", () => functions.GetAsync<TeamWeekResponse>("team-week"), null!) ?? throw new OfflineException();

    public async Task<IReadOnlyList<ScheduleBlock>> GetMemberAssignedBlocksAsync(Guid userId) =>
        await ReadAsync<List<ScheduleBlock>>($"memberblocks:{userId}", async () =>
            (await Client.From<CoachBlockRow>().Filter("user_id", Operator.Equals, userId.ToString()).Get())
                .Models.Select(r => r.ToModel()).Where(b => b.IsAssigned)
                .OrderBy(b => b.Weekday).ThenBy(b => b.StartTime).ToList(), []);

    public Task<IReadOnlyList<ScheduleBlock>> UpdateAssignedBlockAsync(Guid blockId, AssignedBlockChanges c, bool applyToTeam) => WriteAsync(async () =>
    {
        var changes = new Dictionary<string, object?>();
        if (c.Title is not null) changes["title"] = c.Title;
        if (c.Category is { } cat) changes["category"] = DbEnum.ToDb(cat);
        if (c.Weekday is { } wd) changes["weekday"] = wd;
        if (c.StartTime is { } st) changes["start_time"] = st.ToString("HH:mm");
        if (c.DurationMin is { } d) changes["duration_min"] = d;
        if (c.Notes is not null) changes["notes"] = c.Notes.Length == 0 ? null : c.Notes;
        if (c.Active is { } a) changes["active"] = a;
        var res = await functions.PostAsync<UpdateAssignedBlockResponse>("update-assigned-block",
            new { block_id = blockId, apply_to_team = applyToTeam, changes });
        return (IReadOnlyList<ScheduleBlock>)res.Blocks.Select(b => b.ToModel()).ToList();
    });
}

public sealed class TemplateService(SupabaseProvider supabase, LocalCache cache, EdgeFunctions functions)
    : CachedService(supabase, cache), ITemplateService
{
    public async Task<IReadOnlyList<TemplateInfo>> GetTemplatesAsync() =>
        await ReadAsync<List<TemplateInfo>>("templates", async () =>
        {
            var templates = (await Client.From<TemplateRow>().Order("target_hours_week", Ordering.Ascending).Get()).Models;
            var blocks = (await Client.From<TemplateBlockRow>().Get()).Models.Select(b => b.ToModel()).ToList();
            return templates.Select(t => new TemplateInfo(t.ToModel(), blocks.Where(b => b.TemplateId == t.Id).ToList())).ToList();
        }, []);

    public Task<IReadOnlyList<ScheduleBlock>> ApplyAsync(Guid templateId, bool replaceExisting) => WriteAsync(async () =>
    {
        var res = await functions.PostAsync<ApplyTemplateResponse>("apply-template", new { template_id = templateId, replace_existing = replaceExisting });
        return (IReadOnlyList<ScheduleBlock>)res.Blocks.Select(b => b.ToModel()).ToList();
    });

    public Task<AssignTemplateResponse> AssignAsync(Guid templateId, Guid? userId, bool replaceExisting) =>
        WriteAsync(() => functions.PostAsync<AssignTemplateResponse>("assign-template",
            new { template_id = templateId, user_id = userId, replace_existing = replaceExisting }));
}
