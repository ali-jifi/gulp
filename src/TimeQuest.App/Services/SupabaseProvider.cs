using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Supabase.Gotrue;
using Supabase.Gotrue.Interfaces;
using TimeQuest.App.Data;

namespace TimeQuest.App.Services;

/// <summary>Owns the supabase-csharp client (created lazily, only when configured) and the current session.</summary>
public sealed class SupabaseProvider(AppConfig config, DpapiSessionStore sessions)
{
    private Supabase.Client? _client;

    public AppConfig Config => config;
    public bool IsConfigured => config.IsConfigured;

    /// <summary>True when the server could not be reached; the app runs read-only from the cache.</summary>
    public bool IsOffline { get; set; }

    /// <summary>User id from the live session, or from the stored session while offline.</summary>
    public Guid? UserId { get; set; }

    public Supabase.Client Client => _client ??= new Supabase.Client(config.SupabaseUrl, config.SupabaseAnonKey, new Supabase.SupabaseOptions
    {
        AutoRefreshToken = true,
        AutoConnectRealtime = false,
        SessionHandler = sessions,
    });

    public Session? Session => _client?.Auth.CurrentSession;

    public Guid RequireUser() => UserId ?? throw new InvalidOperationException("Not signed in.");

    public void RequireOnline()
    {
        if (!IsConfigured || IsOffline || Session is null) throw new OfflineException();
    }

    public async Task<string> AccessTokenAsync()
    {
        RequireOnline();
        var s = Session!;
        if (s.CreatedAt.ToUniversalTime().AddSeconds(s.ExpiresIn) < DateTime.UtcNow.AddMinutes(1))
            s = await Client.Auth.RefreshSession() ?? s;
        return s.AccessToken!;
    }
}

/// <summary>Persists the Supabase session encrypted with DPAPI (current Windows user) under LocalAppData.</summary>
public sealed class DpapiSessionStore : IGotrueSessionPersistence<Session>
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TimeQuest.Session.v1");

    public void SaveSession(Session session)
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(session);
            File.WriteAllBytes(AppPaths.SessionFile, ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex)
        {
            Log.Error("Saving session failed", ex);
        }
    }

    public void DestroySession()
    {
        try { File.Delete(AppPaths.SessionFile); } catch (Exception ex) { Log.Error("Deleting session failed", ex); }
    }

    public Session? LoadSession()
    {
        try
        {
            if (!File.Exists(AppPaths.SessionFile)) return null;
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(AppPaths.SessionFile), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Session>(bytes);
        }
        catch (Exception ex)
        {
            Log.Error("Loading session failed", ex);
            return null;
        }
    }

    public Task SaveSessionAsync(Session session, CancellationToken cancellationToken = default)
    {
        SaveSession(session);
        return Task.CompletedTask;
    }

    public Task DestroySessionAsync(CancellationToken cancellationToken = default)
    {
        DestroySession();
        return Task.CompletedTask;
    }

    public Task<Session?> LoadSessionAsync(CancellationToken cancellationToken = default) => Task.FromResult(LoadSession());
}

/// <summary>
/// Calls Edge Functions ({url}/functions/v1/{name}) with the user's JWT and the anon key, using the contract's
/// snake_case JSON and mapping the error body to <see cref="ApiException"/>.
/// </summary>
public sealed class EdgeFunctions(SupabaseProvider supabase, HttpClient http)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    /// <summary>AI generation (generate-schedule, propose-adaptation) can take about a minute.</summary>
    public static readonly TimeSpan AiTimeout = TimeSpan.FromSeconds(120);

    public Task<T> PostAsync<T>(string name, object body, TimeSpan? timeout = null) => SendAsync<T>(HttpMethod.Post, name, body, timeout);

    /// <param name="name">Function name, optionally with a query string ("weekly-review?week_start=...").</param>
    public Task<T> GetAsync<T>(string name) => SendAsync<T>(HttpMethod.Get, name, null, null);

    private async Task<T> SendAsync<T>(HttpMethod method, string name, object? body, TimeSpan? timeout)
    {
        var token = await supabase.AccessTokenAsync();
        using var req = new HttpRequestMessage(method, $"{supabase.Config.SupabaseUrl}/functions/v1/{name}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("apikey", supabase.Config.SupabaseAnonKey);
        if (body is not null) req.Content = JsonContent.Create(body, body.GetType(), options: ApiJson.Options);

        HttpResponseMessage res;
        using var cts = new CancellationTokenSource(timeout ?? DefaultTimeout);
        try
        {
            res = await http.SendAsync(req, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested && timeout is not null)
        {
            // A slow AI call is not a lost connection: report it without switching the app offline.
            Log.Info($"{name}: timed out after {timeout}");
            throw new ApiException(504, "timeout", "The request took too long.");
        }
        catch (HttpRequestException ex)
        {
            Log.Error($"{name}: network error", ex);
            throw new OfflineException();
        }

        using (res)
        {
            var text = await res.Content.ReadAsStringAsync();
            if (res.IsSuccessStatusCode) return JsonSerializer.Deserialize<T>(text, ApiJson.Options)!;

            ApiError? error = null;
            try { error = JsonSerializer.Deserialize<ApiErrorBody>(text, ApiJson.Options)?.Error; } catch (JsonException) { }
            Log.Info($"{name}: HTTP {(int)res.StatusCode} {error?.Code} {error?.Message}");
            throw new ApiException((int)res.StatusCode, error?.Code ?? (res.StatusCode == HttpStatusCode.Unauthorized ? "unauthorized" : "internal"),
                error?.Message ?? $"Request failed ({(int)res.StatusCode}).", error?.Details);
        }
    }
}
