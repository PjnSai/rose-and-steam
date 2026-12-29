namespace RoseAndSteam.Staff;

// The reasons are in docs/limits.md
public static class Limits
{
    public const int ShortestUsername = 3;
    public const int LongestUsername = 30;

    // Unicode code points, so an emoji or a Chinese character counts as one
    public const int ShortestPassword = 15;
    public const int LongestPassword = 128;
    public const int PasswordHashRounds = 220_000;

    // The longest username and password make a form of about 2 KB
    public const int SignInFormBytes = 8 * 1024;

    // For the practice lookup as the app starts, which mustn't hold it up
    public static readonly TimeSpan PracticeLookupTime = TimeSpan.FromSeconds(5);

    public const int RecoveryCodes = 10;
    public const int RecoveryCodeLength = 24;

    public static readonly TimeSpan BreachCheckTime = TimeSpan.FromSeconds(5);
    // A real reply was 78 KB on 27 December 2026
    public const int BreachCheckBytes = 1_000_000;
}
