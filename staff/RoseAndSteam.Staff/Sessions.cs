using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RoseAndSteam.Staff.Data;

namespace RoseAndSteam.Staff;

// Sessions are kept here on the server, so that ending one also ends every copy of its
// cookie. .NET's own way (ITicketStore) keeps the old session when someone signs in again.
public class Sessions(StaffDb db, TimeProvider clock)
{
    // What the cookie calls its random token
    public const string Token = "session";

    // Call it with the account locked, in the transaction that checks the code. A reset
    // takes the same lock, so it can't miss a session that is just starting.
    public async Task<string> Start(IdentityUser account)
    {
        var now = clock.GetUtcNow();
        var (idle, oldest) = Cutoffs(now);
        await db.Sessions
            .Where(session => session.AccountId == account.Id && (session.LastUsedAt <= idle || session.StartedAt <= oldest))
            .ExecuteDeleteAsync();

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(Limits.SessionTokenBytes));
        db.Sessions.Add(new() { TokenHash = Hash(token), AccountId = account.Id, StartedAt = now, LastUsedAt = now });
        await db.SaveChangesAsync();
        return token;
    }

    // Checked and noted in one statement, so a session that ends meanwhile isn't brought back
    public async Task<bool> Use(string? token)
    {
        if (token is null) return false;
        var hash = Hash(token);
        var now = clock.GetUtcNow();
        var (idle, oldest) = Cutoffs(now);
        return await db.Sessions
            .Where(session => session.TokenHash == hash && session.LastUsedAt > idle && session.StartedAt > oldest
                && db.Users.Any(account => account.Id == session.AccountId && account.TwoFactorEnabled))
            .ExecuteUpdateAsync(change => change.SetProperty(session => session.LastUsedAt, now)) == 1;
    }

    // Whether there was one to end
    public async Task<bool> End(string token)
    {
        var hash = Hash(token);
        return await db.Sessions.Where(session => session.TokenHash == hash).ExecuteDeleteAsync() == 1;
    }

    public static Task EndAll(StaffDb db, string accountId) =>
        db.Sessions.Where(session => session.AccountId == accountId).ExecuteDeleteAsync();

    // A session last used, or started, at or before these has ended
    private static (DateTimeOffset Idle, DateTimeOffset Oldest) Cutoffs(DateTimeOffset now) =>
        (now - Limits.SessionIdleTime, now - Limits.SessionTime);

    // Fast is fine, as nobody can guess 32 random bytes
    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
