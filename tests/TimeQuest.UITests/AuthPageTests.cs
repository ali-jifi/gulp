namespace TimeQuest.UITests;

public class AuthPageTests
{
    [Fact]
    public void Opens_on_sign_in_when_signed_out()
    {
        using var s = new AppSession("signed-out", fresh: true);
        s.Run(nameof(Opens_on_sign_in_when_signed_out), () =>
        {
            Assert.Equal("Sign in", s.Find("SubmitButton").Name);
            Assert.NotNull(s.Find("Email"));
            Assert.NotNull(s.Find("PasswordInput"));
        });
    }

    [Fact]
    public void Empty_sign_in_shows_validation_error()
    {
        using var s = new AppSession("signed-out", fresh: true);
        s.Run(nameof(Empty_sign_in_shows_validation_error), () =>
        {
            s.Click("SubmitButton");
            s.WaitForText("Enter your email and a password of at least 6 characters.");
        });
    }

    [Fact]
    public void Create_account_mode_shows_sign_up_fields()
    {
        using var s = new AppSession("signed-out", fresh: true);
        s.Run(nameof(Create_account_mode_shows_sign_up_fields), () =>
        {
            s.Find("SignUpItem").Patterns.SelectionItem.Pattern.Select();
            s.Find("Display name");
            FlaUI.Core.Tools.Retry.WhileFalse(() => s.Find("SubmitButton").Name == "Create account", AppSession.Timeout, throwOnTimeout: true);
        });
    }
}
