using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RoseAndSteam.Staff.Data;

namespace RoseAndSteam.Staff;

// How a username is checked and looked up, by the commands and the sign-in page
public static partial class Accounts
{
    public static bool IsUsername(string typed) =>
        typed.Length is >= Limits.ShortestUsername and <= Limits.LongestUsername && PlainCharacters.IsMatch(typed);

    public static Task<IdentityUser?> Find(StaffDb db, string username)
    {
        var normalised = Normalised(username);
        return db.Users.SingleOrDefaultAsync(user => user.NormalizedUserName == normalised);
    }

    // .NET prepares to read an account when it first finds one. Left to the first
    // sign-in after a restart, that would show the username was real.
    public static async Task PractiseLookup(IServiceProvider services, ILogger output)
    {
        // Stops waiting, rather than cancelling, as a connection being opened to a
        // database that never answers doesn't stop when told to
        try { await Task.Run(Lookup).WaitAsync(Limits.PracticeLookupTime); }
        // The app is still useful without it, and /health must answer
        catch (Exception error)
        {
            output.LogWarning("The practice lookup failed: {Error}", Replies.KindOf(error));
        }

        async Task Lookup()
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<StaffDb>();
            var username = await db.Users.OrderBy(user => user.Id).Select(user => user.UserName).FirstOrDefaultAsync();
            if (username is not null) await Find(db, username);
        }
    }

    public static string Normalised(string username) => new UpperInvariantLookupNormalizer().NormalizeName(username);

    [GeneratedRegex(@"^[A-Za-z0-9._-]+\z")]
    private static partial Regex PlainCharacters { get; }
}
