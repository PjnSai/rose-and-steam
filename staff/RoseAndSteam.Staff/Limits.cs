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

    // For every sign-in and sign-out form. The longest username and password make one of about 2 KB
    public const int SignInFormBytes = 8 * 1024;

    // For the practice lookup as the app starts, which mustn't hold it up
    public static readonly TimeSpan PracticeLookupTime = TimeSpan.FromSeconds(5);

    // How long a code lasts is the apps' choice. One slot more each side allows for a
    // slow typist or a clock that is a little out.
    public const int CodeSeconds = 30;
    public const int CodeSlotsEitherSide = 1;

    public static readonly TimeSpan PasswordPassedTime = TimeSpan.FromMinutes(10);
    // Without use, then in all
    public static readonly TimeSpan SessionIdleTime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan SessionTime = TimeSpan.FromHours(8);
    public const int SessionTokenBytes = 32;

    // Wrong tries by one address, in all, and how long it then waits: five, then four
    // more, then three, two and one. From the sixteenth, each one is a day.
    public static TimeSpan? AddressWait(int tries) => tries switch
    {
        5 => TimeSpan.FromMinutes(1),
        9 => TimeSpan.FromMinutes(5),
        12 => TimeSpan.FromMinutes(15),
        14 => TimeSpan.FromHours(1),
        15 => TimeSpan.FromHours(12),
        >= 16 => TimeSpan.FromHours(24),
        _ => null,
    };

    // Wrong authenticator codes for one account, from anywhere, and how long codes then pause
    public static TimeSpan? CodePause(int wrong) => wrong switch
    {
        10 => TimeSpan.FromMinutes(1),
        11 => TimeSpan.FromMinutes(5),
        12 => TimeSpan.FromMinutes(15),
        13 => TimeSpan.FromHours(1),
        14 => TimeSpan.FromHours(12),
        >= 15 => TimeSpan.FromHours(24),
        _ => null,
    };

    // From the last wrong one. It must outlast the longest wait.
    public static readonly TimeSpan TriesKept = TimeSpan.FromHours(48);
    public const int Ipv6BlockBytes = 8;

    public const int FailuresBeforeBotCheck = 3;
    // The longest that Cloudflare makes
    public const int BotTokenLength = 2048;
    public static readonly TimeSpan BotCheckTime = TimeSpan.FromSeconds(5);
    public const int BotCheckBytes = 64 * 1024;
    // How long "is it up?" is remembered
    public static readonly TimeSpan BotCheckKept = TimeSpan.FromMinutes(1);

    public const int RecoveryCodes = 10;
    public const int RecoveryCodeLength = 24;

    public static readonly TimeSpan BreachCheckTime = TimeSpan.FromSeconds(5);
    // A real reply was 78 KB on 27 December 2026
    public const int BreachCheckBytes = 1_000_000;
}
