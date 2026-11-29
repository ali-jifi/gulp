using TimeQuest.App.Data;

namespace TimeQuest.App.Services;

/// <summary>
/// Team hub, competition and cosmetics Edge Functions. Reads fall back to the last cached copy while offline (notices are
/// not cached, so they are shown once); writes need the network.
/// </summary>
public interface ISocialService
{
    /// <summary>Null when the user is not on or owning a team (404 not_found).</summary>
    Task<TeamHubResponse?> GetTeamHubAsync();
    /// <param name="body">Anonymous object with "action" plus the action's fields (snake_case).</param>
    Task<TeamActionResponse> TeamActionAsync(object body);
    Task<CosmeticsResponse?> GetCosmeticsAsync();
    Task<CosmeticsActionResponse> CosmeticsActionAsync(object body);
    /// <summary>A teammate's card from the last team hub (for announcement toasts).</summary>
    PlayerCard? FindCachedPlayer(Guid userId);
}

public sealed class SocialService(SupabaseProvider supabase, LocalCache cache, EdgeFunctions functions)
    : CachedService(supabase, cache), ISocialService
{
    public async Task<TeamHubResponse?> GetTeamHubAsync()
    {
        IReadOnlyList<string> notices = [];
        var hub = await ReadAsync<TeamHubResponse?>($"teamhub:{Uid}", async () =>
        {
            try
            {
                var res = await functions.GetAsync<TeamHubResponse>("team-hub");
                notices = res.Notices ?? [];
                return res with { Notices = [] };
            }
            catch (ApiException ex) when (ex.Status == 404 && ex.Code == "not_found")
            {
                return null;
            }
        }, null);
        return hub is null ? null : hub with { Notices = notices };
    }

    public Task<TeamActionResponse> TeamActionAsync(object body) =>
        WriteAsync(() => functions.PostAsync<TeamActionResponse>("team-action", body));

    public async Task<CosmeticsResponse?> GetCosmeticsAsync()
    {
        IReadOnlyList<string> notices = [];
        var res = await ReadAsync<CosmeticsResponse?>($"cosmetics:{Uid}", async () =>
        {
            var r = await functions.GetAsync<CosmeticsResponse>("cosmetics");
            notices = r.Notices ?? [];
            if (r.Card is not null) Cache.Put($"card:{Uid}", r.Card);
            return r with { Notices = [] };
        }, null);
        return res is null ? null : res with { Notices = notices };
    }

    public Task<CosmeticsActionResponse> CosmeticsActionAsync(object body) =>
        WriteAsync(() => functions.PostAsync<CosmeticsActionResponse>("cosmetics-action", body));

    public PlayerCard? FindCachedPlayer(Guid userId)
    {
        var hub = Cache.Get<TeamHubResponse>($"teamhub:{Uid}");
        if (hub is null) return null;
        return hub.Owner?.UserId == userId ? hub.Owner : hub.Members?.FirstOrDefault(m => m.UserId == userId);
    }
}

public static class SocialErrors
{
    /// <summary>User-facing text for a failed social call (missing function, offline, contract error codes).</summary>
    public static string Friendly(Exception ex) => ex switch
    {
        OfflineException => "You're offline. Team and Locker actions need a connection.",
        ApiException { Code: "insufficient_coins" } => "You don't have enough coins for that.",
        ApiException { Status: 404, Code: not "not_found" } or ApiException { Status: 501 or 502 or 503 }
            => "This feature isn't available on the server yet. Try again later.",
        ApiException { Status: 403 } a => string.IsNullOrWhiteSpace(a.Message) ? "You don't have permission to do that." : a.Message,
        _ => ex.Message,
    };

    /// <summary>True when the Edge Function itself is missing (not deployed yet), as opposed to a contract error.</summary>
    public static bool IsUnavailable(Exception ex) => ex is ApiException { Status: 404, Code: not "not_found" } or ApiException { Status: 501 or 502 or 503 };
}
