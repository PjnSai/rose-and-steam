using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// The four account commands, with a real Postgres, typed answers and a fake breach service
public partial class AccountCommandTests : LogDatabase
{
    private const string Password = "planted crème brûlée 生日🎂";
    private const string NewPassword = "planted second password";
    // Made for each run, so there is no key in the code
    private static readonly string Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private sealed class FakeTerminal(params string?[] answers) : ITerminal
    {
        private readonly Queue<string?> left = new(answers);
        private readonly List<string> shown = [];

        public bool IsReal { get; init; } = true;
        public int Unused => left.Count;
        public string Text => string.Join('\n', shown);

        public string? Ask(string question) => Answer(question);
        // Marked, so a test can tell which answers were asked for out of sight
        public string? AskHidden(string question) => Answer($"[hidden] {question}");
        public void Say(string text) => shown.Add(text);
        public void Complain(string text) => shown.Add(text);

        private string? Answer(string question)
        {
            shown.Add(question);
            return left.Dequeue();
        }
    }

    private static Task<(int ExitCode, string Text)> Run(string command, params string?[] answers) =>
        RunWith(command, new FakeTerminal(answers));

    private static async Task<(int ExitCode, string Text)> RunWith(
        string command, FakeTerminal terminal, HttpMessageHandler? web = null, string? connection = null, string? key = null)
    {
        var exitCode = await new AccountCommands(
            terminal, connection ?? TestDatabase.Accounts, key ?? Key, web ?? new FakeBreachService()).Run(command);
        Assert.Equal(0, terminal.Unused);
        return (exitCode, terminal.Text);
    }

    private static async Task<string> AddMei()
    {
        var (exitCode, text) = await Run("add-staff", "mei", Password, Password);
        Assert.True(exitCode == 0, text);
        return text;
    }

    [Fact]
    public async Task AddStaffMakesAnAccountWith2FaOnAndLogsIt()
    {
        var text = await AddMei();

        var (mei, tokens) = await Account("mei");
        Assert.Equal("MEI", mei.NormalizedUserName);
        Assert.True(mei.TwoFactorEnabled);
        Assert.Equal(PasswordVerificationResult.Success, Passwords.Hasher.VerifyHashedPassword(mei, mei.PasswordHash!, Password));
        AssertTokensMatch(mei, tokens, text);
        Assert.Equal([$"account_created succeeded staff_accounts {mei.Id} mei"], await Log());

        Assert.Equal(2, Regex.Count(text, @"\[hidden\]"));
        Assert.DoesNotContain("[hidden]", text.Split('\n')[0]);
    }

    // The same word typed with one key and with two, as on a phone and a laptop
    [Fact]
    public async Task APasswordMatchesHoweverItsAccentsAreTyped()
    {
        var (exitCode, text) = await Run("add-staff", "mei", "planted cafe\u0301 password", "planted caf\u00e9 password");
        Assert.True(exitCode == 0, text);

        var (mei, _) = await Account("mei");
        Assert.Equal(PasswordVerificationResult.Success,
            Passwords.Hasher.VerifyHashedPassword(mei, mei.PasswordHash!, "planted caf\u00e9 password"));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("A.b-c_9")]
    [InlineData("a12345678901234567890123456789")]
    public async Task AUsernameOf3To30PlainCharactersIsAllowed(string username)
    {
        var (exitCode, text) = await Run("add-staff", username, Password, Password);
        Assert.True(exitCode == 0, text);
        Assert.Equal(username, (await Account(username)).Account.UserName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("a123456789012345678901234567890")]
    [InlineData("planted name")]
    [InlineData(" planted")]
    [InlineData("planted\n")]
    [InlineData("plantéd")]
    [InlineData("planted;")]
    [InlineData("planted生日")]
    public async Task AnyOtherUsernameIsRefusedBeforeAPasswordIsAskedFor(string username)
    {
        var (exitCode, text) = await Run("add-staff", username);
        AssertRefused(exitCode, text, "A username is 3 to 30");
        Assert.DoesNotContain("planted", text);
        await AssertNothingThere();
    }

    [Theory]
    [InlineData("mei")]
    [InlineData("MEI")]
    public async Task AUsernameCannotBeTakenTwice(string username)
    {
        await AddMei();
        var before = await Everything();

        var (exitCode, text) = await Run("add-staff", username);

        AssertRefused(exitCode, text, "That username is taken.");
        Assert.Equal(before, await Everything());
    }

    // The other one arrives during the breach check, after the name was found free
    [Fact]
    public async Task OfTwoAddedAtOnceOnlyOneIsKept()
    {
        var web = new FakeBreachService(async _ =>
        {
            await AddAccount("MEI", "MEI");
            return new() { Content = new StringContent(FakeBreachService.OtherRows) };
        });

        var (exitCode, text) = await RunWith("add-staff", new FakeTerminal("mei", Password, Password), web);

        AssertRefused(exitCode, text, "That username is taken.");
        AssertNoSecretsShown(text);
        Assert.Equal(1, await Count("AspNetUsers"));
        Assert.Equal(0, await Count("AspNetUserTokens"));
        Assert.Empty(await Log());
    }

    [Theory]
    [InlineData("The two passwords are different.", Password, NewPassword)]
    [InlineData("A password is 15 to 128 characters.", "planted short", "planted short")]
    [InlineData("only a name", "Rose & Steam 2026", "Rose & Steam 2026")]
    [InlineData("can't be read", "planted unreadable \ufffd")]
    public async Task ABadPasswordChangesNothing(string reason, params string[] typed)
    {
        await AddMei();
        var before = await Everything();

        var (exitCode, text) = await Run("add-staff", ["lin", .. typed]);
        AssertRefused(exitCode, text, reason);
        (exitCode, text) = await Run("reset-password", ["mei", .. typed]);
        AssertRefused(exitCode, text, reason);

        Assert.Equal(before, await Everything());
    }

    // The password is "planted known password", and its hash is from sha1sum
    [Fact]
    public async Task ABreachedPasswordOrNoAnswerFromTheServiceChangesNothing()
    {
        const string known = "planted known password";
        await AddMei();
        var before = await Everything();

        foreach (var (service, reason) in new (Func<FakeBreachService>, string)[]
        {
            (() => new("62C8EFC131C5A995B6C723E2F8AE1231278:7"), "data breach"),
            (() => new(status: System.Net.HttpStatusCode.ServiceUnavailable), "check didn't work"),
            (() => new(_ => throw new HttpRequestException("planted")), "check didn't work"),
        })
        {
            var (exitCode, text) = await RunWith("add-staff", new FakeTerminal("lin", known, known), service());
            AssertRefused(exitCode, text, reason);
            (exitCode, text) = await RunWith("reset-password", new FakeTerminal("mei", known, known), service());
            AssertRefused(exitCode, text, reason);
        }
        Assert.Equal(before, await Everything());
    }

    [Fact]
    public async Task RemoveStaffDeletesOnlyThatAccountAndLogsIt()
    {
        await AddMei();
        await Run("add-staff", "lin", Password, Password);
        var (mei, _) = await Account("mei");
        var lin = await Account("lin");
        // The tool has no rights here, so the database must clear it away itself
        await Execute(TestDatabase.Admin,
            "INSERT INTO \"AspNetUserClaims\" (\"UserId\", \"ClaimType\") VALUES ($1, 'planted')", mei.Id);

        var (exitCode, text) = await Run("remove-staff", "mei", "mei");

        Assert.True(exitCode == 0, text);
        Assert.Equal(1, await Count("AspNetUsers"));
        Assert.Equal(0, await Count("AspNetUserClaims"));
        Assert.Equal(lin.Tokens, (await Account("lin")).Tokens);
        Assert.Equal(2, await Count("AspNetUserTokens"));
        Assert.Equal($"account_removed succeeded staff_accounts {mei.Id} mei", (await Log())[^1]);
    }

    [Theory]
    [InlineData("MEI")]
    [InlineData("planted")]
    [InlineData("")]
    public async Task RemoveStaffNeedsTheSameNameTwice(string second)
    {
        await AddMei();
        var before = await Everything();

        var (exitCode, text) = await Run("remove-staff", "mei", second);

        AssertRefused(exitCode, text, "The two usernames are different.");
        Assert.Equal(before, await Everything());
    }

    [Fact]
    public async Task ResetPasswordChangesThePasswordAndNot2Fa()
    {
        await AddMei();
        var (old, tokens) = await Account("mei");

        var (exitCode, text) = await Run("reset-password", "mei", NewPassword, NewPassword);

        Assert.True(exitCode == 0, text);
        var (mei, tokensNow) = await Account("mei");
        Assert.Equal(PasswordVerificationResult.Success, Passwords.Hasher.VerifyHashedPassword(mei, mei.PasswordHash!, NewPassword));
        Assert.Equal(PasswordVerificationResult.Failed, Passwords.Hasher.VerifyHashedPassword(mei, mei.PasswordHash!, Password));
        Assert.NotEqual(old.SecurityStamp, mei.SecurityStamp);
        Assert.Equal(tokens, tokensNow);
        Assert.True(mei.TwoFactorEnabled);
        Assert.Equal($"password_reset succeeded staff_accounts {mei.Id} mei", (await Log())[^1]);
    }

    [Fact]
    public async Task Reset2FaReplacesTheKeyAndEveryCode()
    {
        var first = await AddMei();
        var (old, tokens) = await Account("mei");

        var (exitCode, text) = await Run("reset-2fa", "mei");

        Assert.True(exitCode == 0, text);
        var (mei, tokensNow) = await Account("mei");
        AssertTokensMatch(mei, tokensNow, text);
        Assert.NotEqual(ShownKey(first), ShownKey(text));
        Assert.Empty(ShownCodes(first).Intersect(ShownCodes(text)));
        Assert.Empty(tokens.Values.SelectMany(value => value.Split(';')).Intersect(tokensNow.Values.SelectMany(value => value.Split(';'))));
        Assert.Equal(old.PasswordHash, mei.PasswordHash);
        Assert.NotEqual(old.SecurityStamp, mei.SecurityStamp);
        Assert.True(mei.TwoFactorEnabled);
        Assert.Equal($"two_factor_reset succeeded staff_accounts {mei.Id} mei", (await Log())[^1]);
    }

    [Theory]
    [InlineData("remove-staff")]
    [InlineData("reset-password")]
    [InlineData("reset-2fa")]
    public async Task AnUnknownUsernameIsRefusedWithoutRepeatingIt(string command)
    {
        await AddMei();
        var before = await Everything();

        var (exitCode, text) = await Run(command, "planted-name");

        AssertRefused(exitCode, text, "No account has that username.");
        Assert.DoesNotContain("planted", text);
        Assert.Equal(before, await Everything());
    }

    [Theory]
    [InlineData("add-staff")]
    [InlineData("remove-staff")]
    [InlineData("reset-password")]
    [InlineData("reset-2fa")]
    public async Task WithoutARealTerminalNothingIsAsked(string command)
    {
        var (exitCode, text) = await RunWith(command, new FakeTerminal { IsReal = false });
        AssertRefused(exitCode, text, "needs a real terminal");
    }

    // The same, as the owner runs it, with this program reading the output
    [Theory]
    [InlineData("add-staff")]
    [InlineData("reset-2fa")]
    public async Task TheRealCommandStopsWhenItsOutputIsRead(string command)
    {
        var (exitCode, output) = await TestDatabase.Command(TestDatabase.Cleanup, command);
        AssertRefused(exitCode, output.Trim(), "needs a real terminal");
    }

    [Theory]
    [InlineData("add-staff")]
    [InlineData("add-staff", "mei")]
    [InlineData("add-staff", "mei", Password)]
    [InlineData("remove-staff")]
    [InlineData("remove-staff", "mei")]
    [InlineData("reset-password")]
    [InlineData("reset-password", "mei")]
    [InlineData("reset-password", "mei", Password)]
    [InlineData("reset-2fa")]
    public async Task StoppingAtAnyQuestionChangesNothing(string command, params string?[] answers)
    {
        if (command != "add-staff") await AddMei();
        var before = await Everything();

        var (exitCode, text) = await Run(command, [.. answers, null]);

        AssertRefused(exitCode, text, "Nothing was typed.");
        Assert.Equal(before, await Everything());
    }

    [Theory]
    [InlineData("add-staff", "lin", Password, Password)]
    [InlineData("remove-staff", "mei", "mei")]
    [InlineData("reset-password", "mei", NewPassword, NewPassword)]
    [InlineData("reset-2fa", "mei")]
    public async Task IfTheLogEntryIsNotSavedTheActionIsUndoneAndNoSecretIsShown(string command, params string[] answers)
    {
        await AddMei();
        var before = await Everything();

        await Execute(TestDatabase.Admin, "ALTER TABLE security_log RENAME TO hidden");
        (int ExitCode, string Text) result;
        try { result = await Run(command, answers); }
        finally { await Execute(TestDatabase.Admin, "ALTER TABLE hidden RENAME TO security_log"); }

        AssertRefused(result.ExitCode, result.Text, "The database didn't do it (42P01).");
        AssertNoSecretsShown(result.Text);
        Assert.Equal(before, await Everything());
    }

    // Everything works until the very last step, saving
    [Theory]
    [InlineData("add-staff", "lin", Password, Password)]
    [InlineData("reset-2fa", "mei")]
    public async Task IfSavingFailsNoSecretIsShown(string command, params string[] answers)
    {
        await AddMei();
        var before = await Everything();

        var (exitCode, text) = await WhileSaving("RAISE EXCEPTION 'planted'", () => Run(command, answers));

        AssertRefused(exitCode, text, "The database didn't do it (P0001).");
        AssertNoSecretsShown(text);
        Assert.Equal(before, await Everything());
    }

    // The tool gives up waiting, so it can't know, and must not say nothing changed
    [Fact]
    public async Task IfTheConnectionIsLostWhileSavingItSaysItDoesNotKnow()
    {
        var impatient = new NpgsqlConnectionStringBuilder(TestDatabase.Accounts) { CommandTimeout = 1 }.ConnectionString;

        var (exitCode, text) = await WhileSaving("PERFORM pg_sleep(4)",
            () => RunWith("add-staff", new FakeTerminal("mei", Password, Password), connection: impatient));

        Assert.Equal(1, exitCode);
        Assert.Contains("may or may not have been saved", text);
        Assert.DoesNotContain("Nothing was changed", text);
        AssertNoSecretsShown(text);
    }

    [Fact]
    public async Task WrongSettingsAreNamedAndNeverRepeated()
    {
        var wrong = new NpgsqlConnectionStringBuilder(TestDatabase.Accounts) { Password = "planted-wrong" }.ConnectionString;
        foreach (var connection in new[] { wrong, $"{TestDatabase.Accounts};planted", $"{TestDatabase.Accounts};planted=1", "planted", "" })
        {
            var (exitCode, text) = await RunWith("reset-2fa", new FakeTerminal("mei"), connection: connection);
            AssertRefused(exitCode, text, "ConnectionStrings__Accounts");
            Assert.DoesNotContain("planted", text);
        }

        foreach (var command in new[] { "add-staff", "reset-2fa" })
        {
            var (exitCode, text) = await RunWith(command, new FakeTerminal(), key: "planted");
            AssertRefused(exitCode, text, "TwoFactor__Key");
            Assert.DoesNotContain("planted", text);
        }
    }

    // SEC-8, for this step's commands
    [Fact]
    public async Task NoCommandLeavesASecretInTheLogsOrInPostgresOutput()
    {
        var texts = new List<string> { await AddMei() };
        var (first, tokens) = await Account("mei");
        texts.Add((await Run("reset-2fa", "mei")).Text);
        texts.Add((await Run("reset-password", "mei", NewPassword, NewPassword)).Text);
        var (second, tokensNow) = await Account("mei");
        // Refused by Postgres, which prints the text of a statement it refuses
        await Execute(TestDatabase.Admin, "ALTER TABLE security_log RENAME TO hidden");
        try { await Run("reset-password", "mei", Password, Password); }
        finally { await Execute(TestDatabase.Admin, "ALTER TABLE hidden RENAME TO security_log"); }
        await OfTwoAddedAtOnceOnlyOneIsKeptFor("lin");
        texts.Add((await Run("remove-staff", "mei", "mei")).Text);

        string[] typed = [Password, NewPassword, Key];
        string[] stored =
        [
            first.PasswordHash!, second.PasswordHash!, first.SecurityStamp!, second.SecurityStamp!,
            .. tokens.Values, .. tokensNow.Values.SelectMany(value => value.Split(';')),
        ];
        var shown = texts.Take(2).SelectMany(text => ShownCodes(text).Append(ShownKey(text))).ToArray();
        Assert.Equal(22, shown.Length);

        var postgres = (await TestDatabase.Compose("logs", "--no-color", "postgres")).Output;
        // Shows this is the right output, and that it has caught up
        Assert.Contains("relation \"public.security_log\" does not exist", postgres);
        Assert.Contains("duplicate key value", postgres);
        var logs = string.Join('\n', [.. await Rows("security_log::text", "security_log"), .. await Rows("change_log::text", "change_log")]);
        foreach (var secret in (string[])[.. typed, .. stored, .. shown])
        {
            Assert.DoesNotContain(secret, logs);
            Assert.DoesNotContain(secret, postgres);
        }
        foreach (var secret in (string[])[.. typed, .. stored]) Assert.All(texts, text => Assert.DoesNotContain(secret, text));
    }

    // Why BreachedPasswords doesn't use .NET's usual client. The check that ours
    // prints nothing is in AccountTerminalTests, on the real program.
    [Fact]
    public async Task TheUsualWebClientPrintsTheAddressWithPartOfTheHash()
    {
        using var output = new Output();
        await using var services = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(output))
            .AddHttpClient("usual").ConfigurePrimaryHttpMessageHandler(() => new FakeBreachService()).Services
            .BuildServiceProvider();
        using var client = services.GetRequiredService<IHttpClientFactory>().CreateClient("usual");

        using var response = await client.GetAsync(
            "https://api.pwnedpasswords.com/range/5BAA6", TestContext.Current.CancellationToken);

        Assert.Contains("https://api.pwnedpasswords.com/range/5BAA6", output.Text);
    }

    private static async Task OfTwoAddedAtOnceOnlyOneIsKeptFor(string username)
    {
        var web = new FakeBreachService(async _ =>
        {
            await AddAccount(username, username.ToUpperInvariant());
            return new() { Content = new StringContent(FakeBreachService.OtherRows) };
        });
        await RunWith("add-staff", new FakeTerminal(username, Password, Password), web);
    }

    private static async Task AddAccount(string name, string normalised)
    {
        await using var db = Open(TestDatabase.Migrations);
        db.Users.Add(new IdentityUser(name) { NormalizedUserName = normalised });
        await db.SaveChangesAsync();
    }

    private static async Task<(IdentityUser Account, Dictionary<string, string> Tokens)> Account(string name)
    {
        await using var db = Open(TestDatabase.Admin);
        var account = await db.Users.AsNoTracking().SingleAsync(user => user.UserName == name);
        var tokens = await db.UserTokens.AsNoTracking().Where(token => token.UserId == account.Id).ToListAsync();
        // The provider name Identity's own store uses
        Assert.All(tokens, token => Assert.Equal("[AspNetUserStore]", token.LoginProvider));
        return (account, tokens.ToDictionary(token => token.Name, token => token.Value!));
    }

    // What was shown is what was saved, encrypted or hashed
    private static void AssertTokensMatch(IdentityUser account, Dictionary<string, string> tokens, string text)
    {
        Assert.Equal(["AuthenticatorKey", "RecoveryCodes"], tokens.Keys.Order());
        Assert.Equal(ShownKey(text), new TwoFactorSecrets(Key).Decrypt(account.Id, tokens["AuthenticatorKey"]));
        Assert.Equal(10, ShownCodes(text).Length);
        Assert.Equal(ShownCodes(text).Select(TwoFactorSecrets.Hash), tokens["RecoveryCodes"].Split(';'));
    }

    [GeneratedRegex(@"\b[A-Z2-7]{4}( [A-Z2-7]{4}){7}\b")]
    private static partial Regex KeyShape { get; }

    [GeneratedRegex(@"\b[2-9A-Z]{4}(-[2-9A-Z]{4}){5}\b")]
    private static partial Regex CodeShape { get; }

    private static string ShownKey(string text) => Assert.Single(KeyShape.Matches(text)).Value.Replace(" ", "");

    private static string[] ShownCodes(string text) =>
        [.. CodeShape.Matches(text).Select(match => match.Value.Replace("-", ""))];

    private static void AssertNoSecretsShown(string text)
    {
        Assert.Empty(KeyShape.Matches(text));
        Assert.Empty(CodeShape.Matches(text));
    }

    private static void AssertRefused(int exitCode, string text, string reason)
    {
        Assert.Equal(1, exitCode);
        Assert.Contains(reason, text);
        Assert.EndsWith("Nothing was changed.", text);
    }

    private static Task<string[]> Log() => Rows("event, result, db_user, account_id, account_name", "security_log");

    private static Task<long> Count(string table) =>
        TestDatabase.Scalar<long>(TestDatabase.Admin, $"SELECT count(*) FROM \"{table}\"");

    private static async Task AssertNothingThere()
    {
        Assert.Equal(0, await Count("AspNetUsers"));
        Assert.Empty(await Log());
    }

    // Every account, token and log entry, to compare before and after
    private static Task<string> Everything() => TestDatabase.Scalar<string>(TestDatabase.Admin, """
        SELECT concat((SELECT string_agg(a::text, ' ' ORDER BY "Id") FROM "AspNetUsers" AS a), ' ',
            (SELECT string_agg(t::text, ' ' ORDER BY "UserId", "Name") FROM "AspNetUserTokens" AS t), ' ',
            (SELECT string_agg(l::text, ' ' ORDER BY id) FROM security_log AS l))
        """);

    // Runs something in Postgres as the tool's transaction is being saved
    private static async Task<T> WhileSaving<T>(string statement, Func<Task<T>> action)
    {
        await Execute(TestDatabase.Admin, $"""
            CREATE FUNCTION planted() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN {statement}; RETURN NULL; END $$;
            CREATE CONSTRAINT TRIGGER planted AFTER INSERT ON security_log
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION planted()
            """);
        try { return await action(); }
        finally { await Execute(TestDatabase.Admin, "DROP FUNCTION planted() CASCADE"); }
    }
}
