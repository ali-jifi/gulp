using System.Text.Json.Nodes;

namespace TimeQuest.UITests;

/// <summary>Screenshots every page (light: wide and narrow, dark: wide) for visual review. Set TIMEQUEST_UITEST_GALLERY=1 to run.</summary>
public class GalleryTests
{
    private static readonly string[] Links = ["WeekLink", "TemplatesLink", "ReviewLink", "TeamLink", "LockerLink", "ProfileLink"];

    [SignedInFact]
    public void Capture_every_page()
    {
        if (Environment.GetEnvironmentVariable("TIMEQUEST_UITEST_GALLERY") != "1") return;
        try
        {
            SetDarkMode(false);
            Capture("light", [(1440, 900), (1000, 680)]);
            SetDarkMode(true);
            Capture("dark", [(1440, 900)]);
        }
        finally { SetDarkMode(false); }
    }

    private static void Capture(string theme, (int W, int H)[] sizes)
    {
        using var s = new AppSession(SignedInFactAttribute.Profile);
        s.Find("WeekLink");
        foreach (var (w, h) in sizes)
        {
            s.Window.Patterns.Window.Pattern.SetWindowVisualState(FlaUI.Core.Definitions.WindowVisualState.Normal);
            s.Window.Patterns.Transform.Pattern.Resize(w, h);
            foreach (var link in Links)
            {
                s.Nav(link);
                Thread.Sleep(2500);
                s.Shot($"gallery-{theme}-{w}x{h}-{link.Replace("Link", "")}");
            }
        }
    }

    private static void SetDarkMode(bool dark)
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TimeQuest.UITests", SignedInFactAttribute.Profile, "settings.json");
        var json = JsonNode.Parse(File.ReadAllText(file))!;
        json["DarkMode"] = dark;
        File.WriteAllText(file, json.ToJsonString(new() { WriteIndented = true }));
    }
}
