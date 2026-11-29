using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace TimeQuest.App.Services;

public static class AppPaths
{
    public static string DataDir { get; } = Directory.CreateDirectory(
        Environment.GetEnvironmentVariable("TIMEQUEST_DATA_DIR") is { Length: > 0 } dir ? dir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TimeQuest")).FullName;

    public static string LogFile => Path.Combine(DataDir, "timequest.log");
    public static string SessionFile => Path.Combine(DataDir, "session.bin");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string CacheDb => Path.Combine(DataDir, "cache.db");
    public static string LocalConfigFile => Path.Combine(AppContext.BaseDirectory, "appsettings.local.json");
    public static string UserConfigFile => Path.Combine(DataDir, "appsettings.local.json");
    public static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "TimeQuest.exe");
}

public static class Log
{
    private static readonly object Gate = new();

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                var file = new FileInfo(AppPaths.LogFile);
                if (file.Exists && file.Length > 1_000_000) file.Delete();
                File.AppendAllText(AppPaths.LogFile, $"{DateTimeOffset.Now:O} {level} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never crash the app.
        }
    }
}

public sealed class AppConfig
{
    public string SupabaseUrl { get; init; } = "";
    public string SupabaseAnonKey { get; init; } = "";
    public string PostHogApiKey { get; init; } = "";
    public string PostHogHost { get; init; } = "https://us.i.posthog.com";

    public bool IsConfigured =>
        Uri.TryCreate(SupabaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
        && !SupabaseUrl.Contains('<') && !string.IsNullOrWhiteSpace(SupabaseAnonKey) && !SupabaseAnonKey.Contains('<');

    public static AppConfig From(IConfiguration c) => new()
    {
        SupabaseUrl = (c["Supabase:Url"] ?? "").Trim().TrimEnd('/'),
        SupabaseAnonKey = (c["Supabase:AnonKey"] ?? "").Trim(),
        PostHogApiKey = (c["PostHog:ApiKey"] ?? "").Trim(),
        PostHogHost = string.IsNullOrWhiteSpace(c["PostHog:Host"]) ? "https://us.i.posthog.com" : c["PostHog:Host"]!.Trim().TrimEnd('/'),
    };
}

/// <summary>Device-local preferences (not synced): tray, startup, notifications, per-user onboarding.</summary>
public sealed class LocalSettings
{
    public bool CloseToTray { get; set; } = true;
    public bool LaunchAtStartup { get; set; }
    public bool NotificationsEnabled { get; set; } = true;
    /// <summary>Appearance: false = Light (Luna), true = Dark.</summary>
    public bool DarkMode { get; set; }
    public HashSet<string> OnboardedUsers { get; set; } = [];
    public bool TaskPaneCollapsed { get; set; }
    /// <summary>Last local date each daily/weekly prompt was shown, keyed "{userId}:sleep" / "{userId}:checkin".</summary>
    public Dictionary<string, DateOnly> LastPrompts { get; set; } = [];
    public string InstallId { get; set; } = Guid.NewGuid().ToString("N");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static LocalSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<LocalSettings>(File.ReadAllText(AppPaths.SettingsFile)) ?? new();
        }
        catch (Exception ex)
        {
            Log.Error("Reading settings failed", ex);
        }
        var fresh = new LocalSettings();
        fresh.Save();
        return fresh;
    }

    public void Save()
    {
        try { File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(this, Json)); }
        catch (Exception ex) { Log.Error("Saving settings failed", ex); }
    }
}
