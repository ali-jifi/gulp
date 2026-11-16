using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Supabase.Gotrue.Exceptions;
using TimeQuest.App.Services;
using TimeQuest.Core.Models;
using TimeQuest.Core.Rules;

namespace TimeQuest.App.ViewModels;

public sealed partial class AuthViewModel(IAuthService auth, IAnalytics analytics) : ObservableObject
{
    private CancellationTokenSource? _discord;

    [ObservableProperty] public partial bool IsSignUp { get; set; }
    [ObservableProperty] public partial string Email { get; set; } = "";
    [ObservableProperty] public partial string Password { get; set; } = "";
    [ObservableProperty] public partial string DisplayName { get; set; } = "";
    [ObservableProperty] public partial bool IsCoach { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial string? Info { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand), nameof(DiscordCommand))]
    public partial bool IsBusy { get; set; }

    public string TimeZone { get; } = TimeZones.LocalIanaId();

    /// <summary>Raised after a successful sign-in; the view hands off to the main window.</summary>
    public event EventHandler? SignedIn;

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task SubmitAsync()
    {
        Error = Info = null;
        if (string.IsNullOrWhiteSpace(Email) || Password.Length < 6)
        {
            Error = "Enter your email and a password of at least 6 characters.";
            return;
        }
        IsBusy = true;
        try
        {
            if (IsSignUp)
            {
                var name = string.IsNullOrWhiteSpace(DisplayName) ? Email.Split('@')[0] : DisplayName;
                var signedIn = await auth.SignUpAsync(Email, Password, name, IsCoach ? UserRole.Coach : UserRole.Athlete, TimeZone, 1);
                analytics.Capture(AnalyticsEvents.Signup, new Dictionary<string, object?> { ["method"] = "email", ["role"] = IsCoach ? "coach" : "athlete" });
                if (!signedIn)
                {
                    Info = "Check your inbox to confirm your email, then sign in.";
                    IsSignUp = false;
                    return;
                }
            }
            else
            {
                await auth.SignInAsync(Email, Password);
            }
            SignedIn?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Error = Describe(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task DiscordAsync()
    {
        Error = Info = null;
        IsBusy = true;
        _discord = new CancellationTokenSource();
        Info = "Finish signing in with Discord in your browser...";
        try
        {
            if (await auth.SignInWithDiscordAsync(_discord.Token))
                analytics.Capture(AnalyticsEvents.Signup, new Dictionary<string, object?> { ["method"] = "discord", ["role"] = "athlete" });
            Info = null;
            SignedIn?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Info = null;
            Error = Describe(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelDiscord() => _discord?.Cancel();

    private bool CanSubmit() => !IsBusy;

    private static string Describe(Exception ex)
    {
        Log.Error("Auth failed", ex);
        return ex switch
        {
            GotrueException g when g.StatusCode is 400 or 401 or 422 => FirstMessage(g.Message) ?? "Email or password is incorrect.",
            _ when AuthService.IsNetworkError(ex) => "Can't reach the server. Check your connection.",
            OperationCanceledException => "Discord sign-in was cancelled.",
            _ => ex.Message,
        };
    }

    private static string? FirstMessage(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            foreach (var key in new[] { "msg", "error_description", "message" })
                if (doc.RootElement.TryGetProperty(key, out var v)) return v.GetString();
        }
        catch (System.Text.Json.JsonException) { }
        return string.IsNullOrWhiteSpace(json) ? null : json;
    }
}
