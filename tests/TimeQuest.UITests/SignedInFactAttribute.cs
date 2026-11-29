namespace TimeQuest.UITests;

/// <summary>Skips unless the signed-in test profile exists (run setup-test-profile.ps1 once).</summary>
public sealed class SignedInFactAttribute : FactAttribute
{
    public const string Profile = "signed-in";

    public SignedInFactAttribute()
    {
        var session = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TimeQuest.UITests", Profile, "session.bin");
        if (!File.Exists(session))
            Skip = "No signed-in test profile. Run tests/TimeQuest.UITests/setup-test-profile.ps1 once.";
    }
}
