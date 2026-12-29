using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using RoseAndSteam.Staff.Data;

namespace RoseAndSteam.Staff;

// The only way to add or remove staff. It asks for everything, as anything typed
// after a command's name can be seen by other programs and is kept in the history.
public partial class AccountCommands(ITerminal terminal, string? connection, string? twoFactorKey, HttpMessageHandler web)
{
    // Where Identity's own store keeps them
    private const string TokenProvider = "[AspNetUserStore]";
    private const string Taken = "That username is taken.";

    public async Task<int> Run(string command)
    {
        try
        {
            if (!terminal.IsReal)
            {
                throw new Refusal("This command needs a real terminal, with nothing piped in or out.");
            }
            await using var db = new StaffDb(new DbContextOptionsBuilder<StaffDb>().UseNpgsql(connection).Options);
            await (command switch
            {
                "add-staff" => AddStaff(db),
                "remove-staff" => RemoveStaff(db),
                "reset-password" => ResetPassword(db),
                "reset-2fa" => ResetTwoFactor(db),
                _ => throw new ArgumentOutOfRangeException(nameof(command)),
            });
            return 0;
        }
        catch (MaybeSaved error)
        {
            terminal.Complain($"The connection failed at the last step ({error.Reason}), so the change may or may not have been saved. Check before trying again.");
        }
        catch (Refusal refusal)
        {
            terminal.Complain($"{refusal.Message} Nothing was changed.");
        }
        catch (Exception error)
        {
            // Not the message, which can repeat a value or part of the settings
            terminal.Complain($"The database didn't do it ({Reason(error)}). Check ConnectionStrings__Accounts. Nothing was changed.");
        }
        return 1;
    }

    private async Task AddStaff(StaffDb db)
    {
        var secrets = new TwoFactorSecrets(twoFactorKey);
        var username = Answer(terminal.Ask("Username"));
        if (username.Length is < Limits.ShortestUsername or > Limits.LongestUsername || !PlainCharacters.IsMatch(username))
        {
            throw new Refusal($"A username is {Limits.ShortestUsername} to {Limits.LongestUsername} plain letters, numbers, dots, dashes or underscores.");
        }
        if (await Find(db, username) is not null) throw new Refusal(Taken);

        var account = new IdentityUser(username)
        {
            NormalizedUserName = Normalised(username),
            PasswordHash = await NewPasswordHash(username),
            TwoFactorEnabled = true,
        };
        db.Users.Add(account);
        var show = await NewTwoFactor(db, account, secrets);
        await Save(db, SecurityEvent.AccountCreated, account);

        terminal.Say("The account was added.");
        show();
    }

    private async Task RemoveStaff(StaffDb db)
    {
        var account = await AskForAccount(db);
        if (Answer(terminal.Ask("Type the username again to remove it")) != account.UserName)
        {
            throw new Refusal("The two usernames are different.");
        }
        db.Users.Remove(account);
        await Save(db, SecurityEvent.AccountRemoved, account);
        terminal.Say("The account was removed.");
    }

    private async Task ResetPassword(StaffDb db)
    {
        var account = await AskForAccount(db);
        account.PasswordHash = await NewPasswordHash(account.UserName!);
        ChangeStamps(account);
        await Save(db, SecurityEvent.PasswordReset, account);
        terminal.Say("The password was changed. The authenticator app and recovery codes are the same as before.");
    }

    private async Task ResetTwoFactor(StaffDb db)
    {
        var secrets = new TwoFactorSecrets(twoFactorKey);
        var account = await AskForAccount(db);
        account.TwoFactorEnabled = true;
        ChangeStamps(account);
        var show = await NewTwoFactor(db, account, secrets);
        await Save(db, SecurityEvent.TwoFactorReset, account);

        terminal.Say("The old authenticator key and recovery codes no longer work.");
        show();
    }

    private async Task<IdentityUser> AskForAccount(StaffDb db) =>
        await Find(db, Answer(terminal.Ask("Username"))) ?? throw new Refusal("No account has that username.");

    private static Task<IdentityUser?> Find(StaffDb db, string username)
    {
        var normalised = Normalised(username);
        return db.Users.SingleOrDefaultAsync(user => user.NormalizedUserName == normalised);
    }

    private async Task<string> NewPasswordHash(string username)
    {
        var password = Passwords.Normalise(Answer(terminal.AskHidden("Password")));
        if (Passwords.Normalise(Answer(terminal.AskHidden("The same password again"))) != password)
        {
            throw new Refusal("The two passwords are different.");
        }
        Passwords.Check(password, username);
        await new BreachedPasswords(web).Check(password);
        return Passwords.Hasher.HashPassword(new IdentityUser(), password);
    }

    // Returns what shows them, to be called only once they are saved
    private async Task<Action> NewTwoFactor(StaffDb db, IdentityUser account, TwoFactorSecrets secrets)
    {
        var key = TwoFactorSecrets.NewKey();
        var codes = TwoFactorSecrets.NewRecoveryCodes();
        await SetToken(db, account, "AuthenticatorKey", secrets.Encrypt(account.Id, key));
        await SetToken(db, account, "RecoveryCodes", string.Join(';', codes.Select(TwoFactorSecrets.Hash)));

        return () =>
        {
            terminal.Say($"\nAuthenticator key, to type into the app as a time-based key:\n  {TwoFactorSecrets.InGroups(key, ' ')}");
            terminal.Say("\nRecovery codes. Each works once, without the app:");
            foreach (var code in codes) terminal.Say($"  {TwoFactorSecrets.InGroups(code, '-')}");
            terminal.Say("\nThese are shown only now. Keep the codes offline, then close this window.");
        };
    }

    // Updated in place, as this database user can't delete tokens
    private static async Task SetToken(StaffDb db, IdentityUser account, string name, string value)
    {
        var token = await db.UserTokens.FindAsync(account.Id, TokenProvider, name);
        if (token is null)
        {
            db.UserTokens.Add(new() { UserId = account.Id, LoginProvider = TokenProvider, Name = name, Value = value });
        }
        else
        {
            token.Value = value;
        }
    }

    // The first ends the person's sessions. The second makes a save based on the
    // old account fail.
    private static void ChangeStamps(IdentityUser account)
    {
        account.SecurityStamp = Guid.NewGuid().ToString();
        account.ConcurrencyStamp = Guid.NewGuid().ToString();
    }

    private static async Task Save(StaffDb db, SecurityEvent what, IdentityUser account)
    {
        var log = new SecurityLog(db, NullLogger<SecurityLog>.Instance);
        await using var transaction = await db.Database.BeginTransactionAsync();
        // Postgres takes the name for the entry from the account, so it must be there
        if (what == SecurityEvent.AccountRemoved) await log.Write(what, LogResult.Succeeded, account);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new Refusal(Taken);
        }
        if (what != SecurityEvent.AccountRemoved) await log.Write(what, LogResult.Succeeded, account);

        try
        {
            await transaction.CommitAsync();
        }
        // An answer from Postgres means it refused. Anything else means no answer came.
        catch (Exception error) when (error is not PostgresException)
        {
            throw new MaybeSaved(Reason(error));
        }
    }

    private static string Answer(string? typed) => typed ?? throw new Refusal("Nothing was typed.");

    private static string Normalised(string username) => new UpperInvariantLookupNormalizer().NormalizeName(username);

    private static string Reason(Exception error) =>
        (error as PostgresException ?? error.InnerException as PostgresException)?.SqlState ?? error.GetType().Name;

    private sealed class MaybeSaved(string reason) : Exception
    {
        public string Reason => reason;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]+\z")]
    private static partial Regex PlainCharacters { get; }
}
