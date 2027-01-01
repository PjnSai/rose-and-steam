using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RoseAndSteam.Staff.Data;

namespace RoseAndSteam.Staff;

// Counts wrong tries. Each is counted and saved before it is checked, and a right one is
// then taken back. So many at once can't all get in first, and nothing that fails
// afterwards, such as the log, can lose the count.
public class SignInTries(StaffDb db, TimeProvider clock, TwoFactorSecrets secrets)
{
    private const string AddressKind = "address", UsernameKind = "username", CodesKind = "codes";

    // Count includes this one. StartedWait means this one brought the wait on.
    public record Try(string Who, Guid Batch, int Count, bool Allowed, bool StartedWait, DateTimeOffset At, DateTimeOffset Before);

    public string Address(string address) => Scrambled(AddressKind, address);

    // In the same form as accounts are looked up, so mei and MEI share a count
    public string Username(string typed)
    {
        try { typed = Accounts.Normalised(typed); }
        // Not valid Unicode, so no account's
        catch (ArgumentException) { }
        return Scrambled(UsernameKind, typed);
    }

    public static string Codes(string accountId) => $"{CodesKind}:{accountId}";

    // Not allowed while there is a wait, and then not counted either
    public async Task<Try> Take(string who)
    {
        var now = clock.GetUtcNow();
        await RemoveOld(now);

        await using var transaction = await db.Database.BeginTransactionAsync();
        // Makes the row if needed, and locks it either way. The next try waits here, then
        // reads what this one saved.
        var row = (await db.SignInCounts.FromSql($"""
            INSERT INTO public.sign_in_tries (who, batch, tries, last_at) VALUES ({who}, {Guid.NewGuid()}, 0, {now})
            ON CONFLICT (who) DO UPDATE SET tries = sign_in_tries.tries RETURNING *
            """).AsNoTracking().ToListAsync()).Single();
        if (row.WaitUntil > now) return new(who, row.Batch, row.Tries, false, false, now, row.LastAt);

        // It may have got too old since RemoveOld
        var old = row.LastAt <= now - Limits.TriesKept;
        var (batch, count) = old ? (Guid.NewGuid(), 1) : (row.Batch, row.Tries + 1);
        var wait = WaitAfter(who, count);
        await db.SignInCounts.Where(each => each.Who == who).ExecuteUpdateAsync(change => change
            .SetProperty(each => each.Batch, batch)
            .SetProperty(each => each.Tries, count)
            .SetProperty(each => each.LastAt, now)
            .SetProperty(each => each.WaitUntil, now + wait));
        await transaction.CommitAsync();
        return new(who, batch, count, true, wait is not null, now, row.LastAt);
    }

    // For a try that turned out right, or was never checked. A wait goes too, as without
    // this one there weren't enough wrong tries for it.
    public async Task GiveBack(Try one)
    {
        var mine = db.SignInCounts.Where(each => each.Who == one.Who && each.Batch == one.Batch);
        await mine.ExecuteUpdateAsync(change => change
            .SetProperty(each => each.Tries, each => each.Tries - 1)
            // Unless another has come since
            .SetProperty(each => each.LastAt, each => each.LastAt == one.At ? one.Before : each.LastAt)
            .SetProperty(each => each.WaitUntil, (DateTimeOffset?)null));
        await mine.Where(each => each.Tries == 0).ExecuteDeleteAsync();
    }

    public Task Clear(string who) => db.SignInCounts.Where(each => each.Who == who).ExecuteDeleteAsync();

    public static Task ClearCodes(StaffDb db, string accountId)
    {
        var who = Codes(accountId);
        return db.SignInCounts.Where(each => each.Who == who).ExecuteDeleteAsync();
    }

    // How many failures this username has now
    public async Task<int> Failures(string username)
    {
        var (who, oldest) = (Username(username), clock.GetUtcNow() - Limits.TriesKept);
        return await db.SignInCounts.Where(each => each.Who == who && each.LastAt > oldest).Select(each => each.Tries).SingleOrDefaultAsync();
    }

    // Skips any in use, or two of these at once could block each other
    private Task RemoveOld(DateTimeOffset now) => db.Database.ExecuteSqlAsync($"""
        DELETE FROM public.sign_in_tries WHERE who IN (
            SELECT who FROM public.sign_in_tries WHERE last_at <= {now - Limits.TriesKept} FOR UPDATE SKIP LOCKED)
        """);

    private static TimeSpan? WaitAfter(string who, int count) => who.Split(':')[0] switch
    {
        AddressKind => Limits.AddressWait(count),
        CodesKind => Limits.CodePause(count),
        // Never a wait, or anyone could lock a username's owner out
        _ => null,
    };

    // With a key, as a plain hash of an address is undone by trying them all. Each kind
    // has its own key, so an address typed as a username doesn't match it.
    private string Scrambled(string kind, string value) =>
        $"{kind}:{Convert.ToHexString(HMACSHA256.HashData(secrets.KeyFor($"sign-in tries: {kind}"), Encoding.UTF8.GetBytes(value)))}";
}
