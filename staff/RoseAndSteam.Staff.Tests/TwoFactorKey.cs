using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace RoseAndSteam.Staff.Tests;

// The web app doesn't start without a key. Made for each run, so there is none in
// the code. TestDatabase takes it away from the programs it starts.
internal static class TwoFactorKey
{
    public const string Setting = "TwoFactor__Key";
    public static readonly string ForThisRun = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    [ModuleInitializer]
    internal static void Set() => Environment.SetEnvironmentVariable(Setting, ForThisRun);
}
