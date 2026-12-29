using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// SEC-8 and R23: who can add to the logs, what can be added, and what cleanup removes
public class LogTests : LogDatabase
{
    private const string Refused = PostgresErrorCodes.InsufficientPrivilege;
    private const string Invalid = PostgresErrorCodes.CheckViolation;

    private const string AddSecurity = "INSERT INTO security_log (event, result) VALUES ($1, $2)";
    private const string AddChange =
        "INSERT INTO change_log (action, item_type, item_id, account_id) VALUES ($1, $2, $3, $4)";

    // The list the owner approved
    public static readonly TheoryData<string> Events =
    [
        "account_created", "account_removed", "password_reset", "two_factor_reset",
        "password_checked", "code_checked", "recovery_code_checked", "signed_out",
        "address_wait_started", "codes_paused", "bot_check", "logs_cleaned",
    ];

    [Theory]
    [MemberData(nameof(Events))]
    public async Task EachListedEventCanBeAdded(string name)
    {
        await Execute(TestDatabase.App, AddSecurity, name, "succeeded");
        Assert.Equal([name], await Rows("event", "security_log"));
    }

    [Fact]
    public void TheCodeKnowsTheSameEvents() => Assert.Equal(
        Events.Select(row => row.Data).Order(StringComparer.Ordinal),
        Enum.GetNames<SecurityEvent>().Select(JsonNamingPolicy.SnakeCaseLower.ConvertName).Order(StringComparer.Ordinal));

    [Fact]
    public async Task AnEntrySaysWhoWhatWhenAndTheResult()
    {
        var mei = await AddAccount("mei");
        using var output = new Output();
        await using var app = App(output);
        await using var scope = app.Services.CreateAsyncScope();
        var log = scope.ServiceProvider.GetRequiredService<SecurityLog>();
        var before = await Clock();

        await log.Write(SecurityEvent.PasswordChecked, LogResult.Failed, account: null);
        await log.Write(SecurityEvent.RecoveryCodeChecked, LogResult.Succeeded, mei);
        await log.Write(SecurityEvent.BotCheck, LogResult.Unavailable, mei);

        Assert.Equal(
            [
                "password_checked failed staff_app",
                $"recovery_code_checked succeeded staff_app {mei.Id} mei",
                $"bot_check unavailable staff_app {mei.Id} mei",
            ],
            await Rows("event, result, db_user, account_id, account_name", "security_log"));
        Assert.InRange(await LatestTime(), before, await Clock());
    }

    [Fact]
    public async Task AChangeSaysWhoWhatAndWhen()
    {
        var mei = await AddAccount("mei");
        var before = await Clock();

        await Execute(TestDatabase.App, AddChange, "changed", "menu_item", "27", mei.Id);

        Assert.Equal([$"changed menu_item 27 staff_app {mei.Id} mei"],
            await Rows("action, item_type, item_id, db_user, account_id, account_name", "change_log"));
        Assert.InRange(await TestDatabase.Scalar<DateTime>(TestDatabase.Admin, "SELECT at FROM change_log"),
            before, await Clock());
    }

    // now() would give the time the transaction began, which the app chooses
    [Fact]
    public async Task HoldingATransactionOpenDoesNotBackdateAnEntry()
    {
        await using var open = new NpgsqlConnection(TestDatabase.App);
        await open.OpenAsync(TestContext.Current.CancellationToken);
        await Execute(open, "BEGIN");
        await Execute(open, "SELECT pg_sleep(0.1)");
        var later = await Clock();
        await Execute(open, AddSecurity, "signed_out", "succeeded");
        await Execute(open, "COMMIT");

        Assert.True(await LatestTime() > later);
    }

    [Theory]
    [InlineData("SELECT * FROM {0}")]
    [InlineData("UPDATE {0} SET at = now()")]
    [InlineData("DELETE FROM {0}")]
    [InlineData("TRUNCATE {0}")]
    [InlineData("BEGIN; LOCK TABLE {0} IN ACCESS EXCLUSIVE MODE")]
    [InlineData("ALTER TABLE {0} DISABLE TRIGGER ALL")]
    [InlineData("INSERT INTO {0} (id) OVERRIDING SYSTEM VALUE VALUES (1)")]
    [InlineData("INSERT INTO {0} (at) VALUES (now() - interval '1 day')")]
    [InlineData("INSERT INTO {0} (db_user) VALUES ('staff_cleanup')")]
    [InlineData("INSERT INTO {0} (account_name) VALUES ('mei')")]
    [InlineData("COPY {0} FROM STDIN")]
    public async Task TheAppUserCanOnlyAddAndOnlyItsOwnColumns(string sql)
    {
        foreach (var table in new[] { "security_log", "change_log" })
        {
            Assert.Equal(Refused, (await Refusal(TestDatabase.App, string.Format(sql, table))).SqlState);
        }
    }

    [Theory]
    [InlineData("SELECT * FROM clean_logs()")]
    [InlineData("ALTER FUNCTION clean_logs() RESET ALL")]
    [InlineData("DROP FUNCTION clean_logs()")]
    public async Task TheAppUserCannotRunOrChangeTheCleanup(string sql) =>
        Assert.Equal(Refused, (await Refusal(TestDatabase.App, sql)).SqlState);

    [Theory]
    [InlineData("INSERT INTO {0} DEFAULT VALUES")]
    [InlineData("UPDATE {0} SET at = now()")]
    [InlineData("DELETE FROM {0}")]
    [InlineData("TRUNCATE {0}")]
    [InlineData("ALTER FUNCTION clean_logs() RESET ALL")]
    public async Task TheCleanupUserCanDoNothingButRunTheCleanup(string sql)
    {
        foreach (var table in new[] { "security_log", "change_log" })
        {
            Assert.Equal(Refused, (await Refusal(TestDatabase.Cleanup, string.Format(sql, table))).SqlState);
        }
    }

    [Fact]
    public async Task OnlyTheCleanupRunsWithItsOwnersRightsAndOnlyTheCleanupUserMayRunIt()
    {
        Assert.Equal(["clean_logs staff_migrations {staff_cleanup,staff_migrations}"],
            await TestDatabase.Scalar<string[]>(TestDatabase.Admin, """
                SELECT array_agg(concat_ws(' ', proname, proowner::regrole,
                    (SELECT array_agg(grantee::regrole::text ORDER BY grantee::regrole::text)
                     FROM aclexplode(coalesce(proacl, acldefault('f', proowner))))))
                FROM pg_proc WHERE prosecdef AND pronamespace = 'public'::regnamespace
                """));
    }

    [Fact]
    public async Task EveryFunctionHasAFixedSearchPath()
    {
        Assert.Equal(["check_log_entry", "clean_logs"], await TestDatabase.Scalar<string[]>(TestDatabase.Admin, """
            SELECT array_agg(proname::text ORDER BY proname) FROM pg_proc
            WHERE pronamespace = 'public'::regnamespace AND 'search_path=pg_catalog, pg_temp' = ANY (proconfig)
            """));
        Assert.Equal(2, await TestDatabase.Scalar<long>(TestDatabase.Admin,
            "SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace"));
    }

    // A superuser pretending to be the app is the one case where the two differ
    [Fact]
    public async Task TheDatabaseUserIsWhoeverReallyConnected()
    {
        await Execute(TestDatabase.App, AddSecurity, "signed_out", "succeeded");
        await Execute(TestDatabase.Migrations, AddSecurity, "signed_out", "succeeded");
        await Execute(TestDatabase.Cleanup, "SELECT * FROM clean_logs()");
        await using (var open = new NpgsqlConnection(TestDatabase.Admin))
        {
            await open.OpenAsync(TestContext.Current.CancellationToken);
            await Execute(open, "SET ROLE staff_app");
            await Execute(open, AddSecurity, "signed_out", "succeeded");
        }

        Assert.Equal(
            ["signed_out staff_app", "signed_out staff_migrations", "logs_cleaned staff_cleanup", "signed_out postgres"],
            await Rows("event, db_user", "security_log"));
    }

    [Theory]
    [InlineData("added", "menu_item", "27", null)]
    [InlineData("changed", "closed_day", "2026-12-25", null)]
    [InlineData("removed", "a", "A_b-9", null)]
    [InlineData("published", "menu_item", "27", Invalid)]
    [InlineData("changed", "Menu item", "27", Invalid)]
    [InlineData("changed", "", "27", Invalid)]
    [InlineData("changed", "menu_item", "", Invalid)]
    [InlineData("changed", "menu_item", "two words", Invalid)]
    [InlineData("changed", "menu_item", "27\n", Invalid)]
    [InlineData("changed", "menu_item", "生日", Invalid)]
    public async Task AChangeHoldsOnlyShortCodes(string action, string type, string id, string? error)
    {
        var mei = await AddAccount("mei");
        if (error is null) await Execute(TestDatabase.App, AddChange, action, type, id, mei.Id);
        else Assert.Equal(error, (await Refusal(TestDatabase.App, AddChange, action, type, id, mei.Id)).SqlState);
    }

    [Fact]
    public async Task ACodeCanBe40LettersAndNo41()
    {
        var mei = await AddAccount("mei");
        var (fits, tooLong) = (new string('a', 40), new string('a', 41));

        await Execute(TestDatabase.App, AddChange, "added", fits, fits, mei.Id);

        Assert.Equal(Invalid, (await Refusal(TestDatabase.App, AddChange, "added", tooLong, "1", mei.Id)).SqlState);
        Assert.Equal(Invalid, (await Refusal(TestDatabase.App, AddChange, "added", "a", tooLong, mei.Id)).SqlState);
    }

    [Theory]
    [InlineData("signed_in", "succeeded")]
    [InlineData("signed_out", "maybe")]
    [InlineData("", "")]
    public async Task AnUnlistedEventOrResultIsRefused(string name, string result) =>
        Assert.Equal(Invalid, (await Refusal(TestDatabase.App, AddSecurity, name, result)).SqlState);

    [Fact]
    public async Task EmptyValuesAreRefused()
    {
        Assert.Equal(Invalid, (await Refusal(TestDatabase.App, "INSERT INTO security_log (event) VALUES ('signed_out')")).SqlState);
        Assert.Equal(Invalid, (await Refusal(TestDatabase.App, "INSERT INTO security_log (result) VALUES ('failed')")).SqlState);
        Assert.Equal(Invalid, (await Refusal(TestDatabase.App, """
            INSERT INTO change_log (action, item_type, item_id) VALUES ('added', 'menu_item', '27')
            """)).SqlState);
    }

    [Fact]
    public async Task EntriesOutliveTheAccountAndItsRemovalIsLoggedFirst()
    {
        var mei = await AddAccount("mei");
        await Execute(TestDatabase.App, AddChange, "changed", "menu_item", "27", mei.Id);

        // The migrations user, as step 4 takes removing accounts away from the app's user
        await using (var db = Open(TestDatabase.Migrations))
        {
            var cancel = TestContext.Current.CancellationToken;
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            using var output = new Output();
            await new SecurityLog(db, new LoggerFor(output)).Write(SecurityEvent.AccountRemoved, LogResult.Succeeded, mei);
            db.Users.Remove(mei);
            await db.SaveChangesAsync(cancel);
            await transaction.CommitAsync(cancel);
        }

        Assert.Equal(0, await TestDatabase.Scalar<long>(TestDatabase.Admin, "SELECT count(*) FROM \"AspNetUsers\""));
        Assert.Equal([$"account_removed {mei.Id} mei"], await Rows("event, account_id, account_name", "security_log"));
        Assert.Equal([$"menu_item 27 {mei.Id} mei"], await Rows("item_type, item_id, account_id, account_name", "change_log"));

        // Logged after the removal it is refused, so the order can't be got wrong
        Assert.Equal(Invalid, (await Refusal(TestDatabase.App,
            "INSERT INTO security_log (event, result, account_id) VALUES ('account_removed', 'succeeded', $1)",
            mei.Id)).SqlState);
    }

    [Fact]
    public async Task NothingTiesTheLogsToTheAccounts() => Assert.Equal(0, await TestDatabase.Scalar<long>(
        TestDatabase.Admin, """
        SELECT count(*) FROM pg_constraint
        WHERE contype = 'f' AND conrelid IN ('security_log'::regclass, 'change_log'::regclass)
        """));

    [Fact]
    public async Task WithoutItsEntryAnActionIsUndone()
    {
        var mei = await AddAccount("mei");
        using var output = new Output();
        await using var app = App(output);

        await Execute(TestDatabase.Admin, "ALTER TABLE security_log RENAME TO hidden");
        try
        {
            await Assert.ThrowsAsync<PostgresException>(() => CountAFailure(app, mei.Id));
        }
        finally
        {
            await Execute(TestDatabase.Admin, "ALTER TABLE hidden RENAME TO security_log");
        }

        Assert.Equal(0, await Failures());
        Assert.Contains("Security log entry not saved: password_checked failed", output.Text);
        Assert.DoesNotContain(mei.Id, output.Text);
        Assert.DoesNotContain("mei", output.Text);

        // The same action works once the log does
        await CountAFailure(app, mei.Id);
        Assert.Equal(1, await Failures());
        Assert.Equal(["password_checked mei"], await Rows("event, account_name", "security_log"));
    }

    [Fact]
    public async Task AnUndoneActionLeavesNoEntry()
    {
        var mei = await AddAccount("mei");
        await using var db = Open(TestDatabase.App);
        await using (await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            using var output = new Output();
            await new SecurityLog(db, new LoggerFor(output)).Write(SecurityEvent.PasswordReset, LogResult.Succeeded, mei);
        }
        Assert.Empty(await Rows("event", "security_log"));
    }

    [Fact]
    public async Task TheCleanupCommandRemovesOnlyOldEntries()
    {
        var mei = await AddAccount("mei");
        var now = await Clock();
        await AddOld(now.AddDays(-90).AddMinutes(-1), "password_reset", now.AddYears(-1).AddMinutes(-1), "old", mei.Id);
        await AddOld(now.AddDays(-90).AddMinutes(1), "signed_out", now.AddYears(-1).AddMinutes(1), "kept", mei.Id);
        await AddOld(now, "code_checked", now.AddDays(-91), "past-90-days", mei.Id);

        var (exitCode, output) = await TestDatabase.Command(TestDatabase.Cleanup, "clean-logs");

        Assert.True(exitCode == 0, output);
        Assert.Equal("Removed 1 from the security log and 1 from the change log.", output.Trim());
        Assert.Equal(["signed_out", "code_checked", "logs_cleaned"], await Rows("event", "security_log"));
        Assert.Equal(["kept", "past-90-days"], await Rows("item_id", "change_log"));

        // Run again, there is nothing left to remove
        (_, output) = await TestDatabase.Command(TestDatabase.Cleanup, "clean-logs");
        Assert.Equal("Removed 0 from the security log and 0 from the change log.", output.Trim());
    }

    // now() stands still in a transaction, so the exact limit can be tried. London's
    // clocks change, so 90 days counted there can be an hour out.
    [Theory]
    [InlineData("UTC")]
    [InlineData("Europe/London")]
    [InlineData("Australia/Sydney")]
    public async Task AnEntryExactlyAtTheLimitIsKeptWhateverTheTimeZone(string zone)
    {
        var mei = await AddAccount("mei");
        await using var open = new NpgsqlConnection(TestDatabase.Admin);
        await open.OpenAsync(TestContext.Current.CancellationToken);
        await Execute(open, "BEGIN");
        await Execute(open, $"SET LOCAL TimeZone = '{zone}'");
        await using var clock = new NpgsqlCommand("SELECT now()", open);
        var now = (DateTime)(await clock.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        var microsecond = TimeSpan.FromMicroseconds(1);

        await AddOld(open, now.AddDays(-90), "signed_out", now.AddYears(-1), "kept", mei.Id);
        await AddOld(open, now.AddDays(-90) - microsecond, "password_reset", now.AddYears(-1) - microsecond, "old", mei.Id);
        await Execute(open, "SELECT * FROM clean_logs()");
        await Execute(open, "COMMIT");

        Assert.Equal(["signed_out", "logs_cleaned"], await Rows("event", "security_log"));
        Assert.Equal(["kept"], await Rows("item_id", "change_log"));
    }

    private static Task<DateTime> Clock() =>
        TestDatabase.Scalar<DateTime>(TestDatabase.Admin, "SELECT clock_timestamp()");

    private static Task<DateTime> LatestTime() =>
        TestDatabase.Scalar<DateTime>(TestDatabase.Admin, "SELECT max(at) FROM security_log");

    private static Task<long> Failures() =>
        TestDatabase.Scalar<long>(TestDatabase.Admin, "SELECT \"LastCodeStep\" FROM \"AspNetUsers\"");

    // The pattern every logged action follows: one transaction for both. The count is
    // kept in the only account column the app may change.
    private static async Task CountAFailure(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> app, string id)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Data.StaffDb>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var account = await db.Users.SingleAsync(user => user.Id == id);
        db.Entry(account).Property<long>("LastCodeStep").CurrentValue++;
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<SecurityLog>()
            .Write(SecurityEvent.PasswordChecked, LogResult.Failed, account);
        await transaction.CommitAsync();
    }

    private static async Task AddOld(DateTime security, string name, DateTime change, string item, string account)
    {
        await using var open = new NpgsqlConnection(TestDatabase.Admin);
        await open.OpenAsync();
        await AddOld(open, security, name, change, item, account);
    }

    // Only Postgres's own administrator can choose the time of an entry
    private static async Task AddOld(
        NpgsqlConnection open, DateTime security, string name, DateTime change, string item, string account)
    {
        await Execute(open, "INSERT INTO security_log (at, event, result) VALUES ($1, $2, 'succeeded')", security, name);
        await Execute(open, """
            INSERT INTO change_log (at, action, item_type, item_id, account_id) VALUES ($1, 'changed', 'menu_item', $2, $3)
            """, change, item, account);
    }
}
