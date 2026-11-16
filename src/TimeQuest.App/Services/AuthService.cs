using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Supabase.Gotrue;
using Supabase.Gotrue.Exceptions;
using TimeQuest.Core.Models;
using static Supabase.Gotrue.Constants;

namespace TimeQuest.App.Services;

public sealed class AuthService(SupabaseProvider supabase, DpapiSessionStore sessions) : IAuthService
{
    public Guid? UserId => supabase.UserId;
    public bool IsOffline => supabase.IsOffline;

    public async Task<StartupAuthState> InitializeAsync()
    {
        if (!supabase.IsConfigured) return StartupAuthState.NotConfigured;

        var stored = sessions.LoadSession();
        try
        {
            await supabase.Client.InitializeAsync();
            if (supabase.Session is not null) await supabase.Client.Auth.RefreshSession();
            supabase.IsOffline = false;
        }
        catch (Exception ex) when (IsNetworkError(ex))
        {
            Log.Info($"Starting offline: {ex.Message}");
            supabase.IsOffline = true;
            supabase.UserId = ParseId(stored?.User?.Id);
            return supabase.UserId is null ? StartupAuthState.SignedOut : StartupAuthState.SignedIn;
        }
        catch (Exception ex)
        {
            Log.Error("Session refresh failed; signing out", ex);
            sessions.DestroySession();
            supabase.UserId = null;
            return StartupAuthState.SignedOut;
        }

        supabase.UserId = ParseId(supabase.Session?.User?.Id);
        return supabase.UserId is null ? StartupAuthState.SignedOut : StartupAuthState.SignedIn;
    }

    public async Task<bool> SignUpAsync(string email, string password, string displayName, UserRole role, string timeZone, int avatarBase)
    {
        EnsureReachable();
        var session = await supabase.Client.Auth.SignUp(email.Trim(), password, new SignUpOptions
        {
            Data = new Dictionary<string, object>
            {
                ["role"] = DbEnum.ToDb(role),
                ["display_name"] = displayName.Trim(),
                ["timezone"] = timeZone,
                ["avatar_base"] = avatarBase.ToString(),
            },
        });
        supabase.UserId = ParseId(session?.User?.Id);
        return session?.AccessToken is not null && supabase.UserId is not null;
    }

    public async Task SignInAsync(string email, string password)
    {
        EnsureReachable();
        var session = await supabase.Client.Auth.SignIn(email.Trim(), password);
        supabase.UserId = ParseId(session?.User?.Id) ?? throw new InvalidOperationException("Sign-in returned no session.");
    }

    /// <summary>Discord OAuth: PKCE through the system browser, redirected back to a loopback listener on 127.0.0.1.</summary>
    public async Task<bool> SignInWithDiscordAsync(CancellationToken cancellationToken)
    {
        EnsureReachable();
        var port = FreePort();
        var redirect = $"http://127.0.0.1:{port}/auth/callback/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect);
        listener.Start();

        var state = await supabase.Client.Auth.SignIn(Provider.Discord, new SignInOptions { FlowType = OAuthFlowType.PKCE, RedirectTo = redirect });
        Process.Start(new ProcessStartInfo(state.Uri.ToString()) { UseShellExecute = true });

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        await using var _ = timeout.Token.Register(listener.Stop);

        HttpListenerContext ctx;
        try { ctx = await listener.GetContextAsync(); }
        catch (Exception) when (timeout.IsCancellationRequested) { throw new OperationCanceledException("Discord sign-in was cancelled or timed out."); }

        var code = ctx.Request.QueryString["code"];
        var error = ctx.Request.QueryString["error_description"] ?? ctx.Request.QueryString["error"];
        await RespondAsync(ctx.Response, code is not null
            ? "Signed in to TimeQuest. You can close this tab and return to the app."
            : $"Sign-in failed: {WebUtility.HtmlEncode(error ?? "no code returned")}");

        if (code is null) throw new InvalidOperationException(error ?? "Discord sign-in failed.");
        var session = await supabase.Client.Auth.ExchangeCodeForSession(state.PKCEVerifier!, code);
        supabase.UserId = ParseId(session?.User?.Id) ?? throw new InvalidOperationException("Discord sign-in returned no session.");
        return session!.User!.CreatedAt > DateTime.UtcNow.AddMinutes(-10);
    }

    public async Task<bool> TryReconnectAsync()
    {
        if (!supabase.IsOffline || !supabase.IsConfigured) return !supabase.IsOffline;
        var stored = sessions.LoadSession();
        if (stored?.AccessToken is null || stored.RefreshToken is null) return false;
        try
        {
            await supabase.Client.Auth.SetSession(stored.AccessToken, stored.RefreshToken, true);
            supabase.UserId = ParseId(supabase.Session?.User?.Id) ?? supabase.UserId;
            supabase.IsOffline = false;
            return true;
        }
        catch (Exception ex) when (IsNetworkError(ex))
        {
            return false;
        }
    }

    public async Task SignOutAsync()
    {
        try
        {
            if (!supabase.IsOffline && supabase.Session is not null) await supabase.Client.Auth.SignOut();
        }
        catch (Exception ex)
        {
            Log.Error("Sign out failed", ex);
        }
        sessions.DestroySession();
        supabase.UserId = null;
    }

    private void EnsureReachable()
    {
        if (!supabase.IsConfigured) throw new InvalidOperationException("Supabase is not configured.");
        supabase.IsOffline = false;
    }

    private static async Task RespondAsync(HttpListenerResponse response, string message)
    {
        var html = $"<!doctype html><html><body style=\"background:#0E0E0E;color:#F1EEE9;font-family:Segoe UI,sans-serif;padding:48px\"><h2 style=\"color:#D04A30\">TimeQuest</h2><p>{message}</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(html);
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
        response.Close();
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static Guid? ParseId(string? id) => Guid.TryParse(id, out var g) ? g : null;

    internal static bool IsNetworkError(Exception ex) => ex switch
    {
        HttpRequestException or TaskCanceledException or SocketException or Data.OfflineException => true,
        GotrueException g => g.StatusCode == 0 || g.InnerException is not null && IsNetworkError(g.InnerException),
        Supabase.Postgrest.Exceptions.PostgrestException p => p.StatusCode == 0 || p.InnerException is not null && IsNetworkError(p.InnerException),
        _ => ex.InnerException is not null && IsNetworkError(ex.InnerException),
    };
}
