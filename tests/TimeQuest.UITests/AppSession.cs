using System.Diagnostics;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.UIA3;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace TimeQuest.UITests;

/// <summary>Launches TimeQuest.exe against an isolated data folder and wraps common UI Automation lookups.</summary>
public sealed class AppSession : IDisposable
{
    public static readonly string RepoRoot = FindRepoRoot();
    public static readonly string ScreenshotDir = Path.Combine(RepoRoot, "tests", "TimeQuest.UITests", "TestResults", "screenshots");
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly Application _app;
    private readonly UIA3Automation _automation = new();
    public Window Window { get; }

    /// <param name="profile">Data folder name under %LocalAppData%\TimeQuest.UITests. Kept between runs so sign-in happens once.</param>
    /// <param name="fresh">Delete the folder first (signed out, no settings).</param>
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    // Without this, coordinates and screenshots are off on scaled displays.
    static AppSession() => SetProcessDpiAwarenessContext(-4); // PER_MONITOR_AWARE_V2

    public AppSession(string profile, bool fresh = false)
    {
        var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TimeQuest.UITests", profile);
        if (fresh && Directory.Exists(dataDir)) Directory.Delete(dataDir, recursive: true);

        // The app is single-instance, so any running copy (including your own) has to go first.
        foreach (var p in Process.GetProcessesByName("TimeQuest"))
        {
            // A process that is already exiting can deny access; it's gone a moment later.
            try { p.Kill(); p.WaitForExit(5000); } catch { Thread.Sleep(1000); }
        }

        var exe = Environment.GetEnvironmentVariable("TIMEQUEST_EXE") is { Length: > 0 } e ? e
            : Path.Combine(RepoRoot, @"src\TimeQuest.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\TimeQuest.exe");
        if (!File.Exists(exe))
            throw new FileNotFoundException($"Build the app first (dotnet build src/TimeQuest.App) or set TIMEQUEST_EXE. Not found: {exe}");

        var psi = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)! };
        psi.Environment["TIMEQUEST_DATA_DIR"] = dataDir;
        _app = Application.Launch(psi);
        Window = Retry.WhileNull(() => _app.GetMainWindow(_automation, TimeSpan.FromSeconds(1)), Timeout, throwOnTimeout: true).Result!;
    }

    public AutomationElement? TryFind(string idOrName, TimeSpan? timeout = null) =>
        Retry.WhileNull(() => Window.FindFirstDescendant(cf => cf.ByAutomationId(idOrName).Or(cf.ByName(idOrName))),
            timeout ?? Timeout).Result;

    public AutomationElement Find(string idOrName, TimeSpan? timeout = null) =>
        TryFind(idOrName, timeout) ?? throw new InvalidOperationException($"'{idOrName}' not found. {Shot("not-found-" + idOrName)}");

    public void Click(string idOrName) => Find(idOrName).Patterns.Invoke.Pattern.Invoke();

    /// <summary>Clicks a task-pane link, opening the pane first if a narrow window auto-hid it (and hiding it again after).</summary>
    public void Nav(string link)
    {
        var hidden = TryFind(link, TimeSpan.FromSeconds(1)) is null;
        if (hidden) Click("Task pane");
        Click(link);
        if (hidden) Click("Task pane");
    }

    public void Type(string idOrName, string text)
    {
        var box = Find(idOrName);
        if (box.Patterns.Value.IsSupported) box.Patterns.Value.Pattern.SetValue(text);
        else box.AsTextBox().Enter(text);
    }

    /// <summary>Waits until an element with this text appears anywhere in the window.</summary>
    public AutomationElement WaitForText(string text, TimeSpan? timeout = null) =>
        Retry.WhileNull(() => Window.FindFirstDescendant(cf => cf.ByName(text)), timeout ?? Timeout).Result
        ?? throw new InvalidOperationException($"Text '{text}' never appeared. {Shot("missing-text")}");

    /// <summary>Saves a screenshot of the window and returns a message pointing to it.</summary>
    public string Shot(string name)
    {
        try
        {
            Directory.CreateDirectory(ScreenshotDir);
            var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var path = Path.Combine(ScreenshotDir, $"{DateTime.Now:HHmmss}-{safe}.png");
            Capture.Element(Window).ToFile(path);
            return $"Screenshot: {path}";
        }
        catch (Exception ex) { return $"(screenshot failed: {ex.Message})"; }
    }

    /// <summary>Runs a test body and screenshots the window if it fails.</summary>
    public void Run(string testName, Action body)
    {
        try { body(); }
        catch (Exception ex) when (ex is not FileNotFoundException)
        {
            throw new Exception($"{ex.Message}\n{Shot(testName)}", ex);
        }
    }

    public void Dispose()
    {
        // Closing only hides to the tray, so end the process.
        try { if (!_app.HasExited) _app.Kill(); } catch { }
        _app.Dispose();
        _automation.Dispose();
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "TimeQuest.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("TimeQuest.sln not found above the test output folder.");
    }
}
