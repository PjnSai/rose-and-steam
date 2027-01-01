using Microsoft.AspNetCore.Identity;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// Needs no database, so it runs beside the tests that do
public class MissingKeyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("planted-key")]
    public async Task WithoutAGoodTwoFactorKeyTheWebAppNamesTheSettingAndStops(string? key)
    {
        var (exitCode, output) = await TestDatabase.Web(key);
        Assert.Equal(1, exitCode);
        Assert.Equal("TwoFactor__Key must be 32 random bytes in base64.", output.Trim());
    }
}

// What doesn't need TwoFactor__Key, and the migration for the code step
public class SetupTests : LogDatabase
{
    private const string Before = "StaffAccountsUser";

    // People and jobs that run these mustn't need the key. MissingKeyTests shows that
    // programs started this way don't have it.
    [Fact]
    public async Task MigratingAndCleaningTheLogsDoNotNeedTheTwoFactorKey()
    {
        var migration = await TestDatabase.Migrate(TestDatabase.Migrations);
        Assert.True(migration.ExitCode == 0, migration.Output);
        // If dotnet ef ever starts Program.cs, it only prints a fault there and carries on
        Assert.DoesNotContain("error", migration.Output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TwoFactor", migration.Output);

        var cleaning = await TestDatabase.Command(TestDatabase.Cleanup, "clean-logs");
        Assert.True(cleaning.ExitCode == 0, cleaning.Output);
    }

    [Fact]
    public async Task TheMigrationCanBeUndoneAndAppliedAgainWithoutTouchingAnAccount()
    {
        string[] narrow = ["AspNetUserTokens.Value", "AspNetUsers.LastCodeStep", "sign_in_tries.batch",
            "sign_in_tries.last_at", "sign_in_tries.tries", "sign_in_tries.wait_until", "staff_sessions.last_used_at"];
        await using (var db = Open(TestDatabase.Migrations))
        {
            var mei = new IdentityUser("mei") { NormalizedUserName = "MEI", PasswordHash = "planted", TwoFactorEnabled = true };
            db.Users.Add(mei);
            db.UserTokens.Add(new() { UserId = mei.Id, LoginProvider = "planted", Name = "planted", Value = "planted" });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        var account = await Account();
        Assert.Equal(narrow, await Updatable());

        try
        {
            await Migrate(Before);
            Assert.Equal(account, await Account());
            Assert.Equal(0, await StepColumns());
            // All 15 columns of accounts and 4 of tokens, as before this step
            var wide = await Updatable();
            Assert.Equal(19, wide.Length);
            Assert.Contains("AspNetUsers.PasswordHash", wide);
        }
        finally { await Migrate(); }

        Assert.Equal(account, await Account());
        Assert.Equal(1, await StepColumns());
        Assert.Equal(0, await TestDatabase.Scalar<long>(TestDatabase.Admin, "SELECT \"LastCodeStep\" FROM \"AspNetUsers\""));
        Assert.Equal(narrow, await Updatable());
    }

    private static async Task Migrate(string? to = null)
    {
        var (exitCode, output) = await TestDatabase.Migrate(TestDatabase.Migrations, to);
        Assert.True(exitCode == 0, output);
    }

    // Everything about the account and its token but the new column
    private static Task<string> Account() => TestDatabase.Scalar<string>(TestDatabase.Admin, """
        SELECT concat((SELECT to_jsonb(a) - 'LastCodeStep' FROM "AspNetUsers" AS a), (SELECT to_jsonb(t) FROM "AspNetUserTokens" AS t))
        """);

    private static Task<long> StepColumns() => TestDatabase.Scalar<long>(TestDatabase.Admin,
        "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND column_name = 'LastCodeStep'");

    // Postgres lists a right on a whole table once for each column here
    private static Task<string[]> Updatable() => TestDatabase.Scalar<string[]>(TestDatabase.Admin, """
        SELECT coalesce(array_agg((table_name || '.' || column_name)::text ORDER BY table_name COLLATE "C", column_name COLLATE "C"), '{}')
        FROM information_schema.column_privileges WHERE grantee = 'staff_app' AND privilege_type = 'UPDATE'
        """);
}
