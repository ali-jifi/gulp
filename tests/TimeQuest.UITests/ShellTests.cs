namespace TimeQuest.UITests;

/// <summary>Needs the signed-in test profile. These tests only navigate and read; they don't change account data.</summary>
public class ShellTests
{
    private static AppSession Open()
    {
        var s = new AppSession(SignedInFactAttribute.Profile);
        if (s.TryFind("WeekLink") is null)
        {
            var why = s.TryFind("SubmitButton", TimeSpan.Zero) is not null ? "the test session expired"
                : "onboarding isn't finished";
            var shot = s.Shot("not-signed-in");
            s.Dispose();
            throw new InvalidOperationException($"Shell didn't load ({why}). Re-run setup-test-profile.ps1. {shot}");
        }
        return s;
    }

    [SignedInFact]
    public void Every_nav_link_opens_its_page()
    {
        using var s = Open();
        s.Run(nameof(Every_nav_link_opens_its_page), () =>
        {
            (string link, string[] expected)[] pages =
            [
                ("TemplatesLink", ["Apply to my week", "Open week"]),
                ("ReviewLink", ["Weekly review"]),
                ("TeamLink", ["Join", "Overview"]),
                ("LockerLink", ["Your card"]),
                ("ProfileLink", ["AvatarPicker"]),
                ("WeekLink", ["PageScroll"]),
            ];
            foreach (var (link, expected) in pages)
            {
                s.Nav(link);
                var found = FlaUI.Core.Tools.Retry.WhileFalse(
                    () => expected.Any(e => s.TryFind(e, TimeSpan.Zero) is not null), AppSession.Timeout).Result;
                if (!found) Assert.Fail($"{link} didn't show any of: {string.Join(", ", expected)}. {s.Shot(link)}");
            }
        });
    }

    [SignedInFact]
    public void Invalid_invite_code_shows_error()
    {
        using var s = Open();
        s.Run(nameof(Invalid_invite_code_shows_error), () =>
        {
            s.Nav("TeamLink");
            if (s.TryFind("Join", TimeSpan.FromSeconds(5)) is null)
                return; // Test account is already on a team, so there's no join form.
            s.Type("InviteCodeBox", "AB-1");
            s.Click("Join");
            s.WaitForText("Invite codes are 6 letters or numbers.");
        });
    }
}
