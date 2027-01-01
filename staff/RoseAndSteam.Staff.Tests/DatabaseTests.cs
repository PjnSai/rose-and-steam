using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using RoseAndSteam.Staff.Data;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

[Collection(TestDatabase.Shared)]
public class DatabaseTests(TestDatabase database)
{
    private const string Refused = PostgresErrorCodes.InsufficientPrivilege;

    [Fact]
    public async Task PostgresIsVersion18AndReachableOnlyFromThisComputer()
    {
        Assert.StartsWith("18.", await TestDatabase.Scalar<string>(TestDatabase.Admin, "SHOW server_version"));

        var port = await TestDatabase.Compose("port", "postgres", "5432");
        Assert.StartsWith("127.0.0.1:", port.Output);
    }

    [Fact]
    public void StartingTheAppCreatesNoTables() => Assert.Equal(0, database.TablesAfterAppStarted);

    [Fact]
    public void TheMigrationCommandIsRefusedForTheAppUser()
    {
        Assert.NotEqual(0, database.MigrationAsApp.ExitCode);
        Assert.Contains("permission denied for schema public", database.MigrationAsApp.Output);
    }

    [Fact]
    public async Task TheMigrationCommandMakesTheStaffTablesAndNoRoleTables()
    {
        Assert.True(database.Migration.ExitCode == 0, database.Migration.Output);

        Assert.Equal(
            ["AspNetUserClaims", "AspNetUserLogins", "AspNetUserTokens", "AspNetUsers", "__EFMigrationsHistory",
                "change_log", "security_log", "sign_in_tries", "staff_sessions"],
            (await Tables()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheMigrationsMatchTheCode()
    {
        using var db = Open(TestDatabase.Migrations);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task TheMigrationsUserOwnsEveryTableAndTheOthersOwnNothing()
    {
        Assert.NotEmpty(await Tables());
        Assert.Equal(0, await TestDatabase.Scalar<long>(TestDatabase.Admin,
            "SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tableowner <> 'staff_migrations'"));
        Assert.Equal(0, await TestDatabase.Scalar<long>(TestDatabase.Admin, """
            SELECT count(*) FROM pg_shdepend
            WHERE deptype = 'o' AND refobjid IN (
                'staff_app'::regrole, 'staff_cleanup'::regrole, 'staff_accounts'::regrole)
            """));
    }

    [Theory]
    [InlineData("staff_migrations")]
    [InlineData("staff_app")]
    [InlineData("staff_cleanup")]
    [InlineData("staff_accounts")]
    public async Task NoUserHasSpecialPowersOrBelongsToAnother(string user)
    {
        Assert.Equal(0, await TestDatabase.Scalar<long>(TestDatabase.Admin, $"""
            SELECT (SELECT count(*) FROM pg_roles WHERE rolname = '{user}'
                    AND (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls))
                 + (SELECT count(*) FROM pg_auth_members WHERE member = '{user}'::regrole)
            """));
    }

    [Theory]
    [InlineData("CREATE TABLE planted (id int)")]
    [InlineData("CREATE TEMP TABLE planted (id int)")]
    [InlineData("CREATE SCHEMA planted")]
    [InlineData("CREATE ROLE planted")]
    [InlineData("SET ROLE staff_migrations")]
    [InlineData("SELECT * FROM \"__EFMigrationsHistory\"")]
    public async Task TheAppUserIsRefused(string sql) => Assert.Equal(Refused, await ErrorFrom(TestDatabase.App, sql));

    [Theory]
    [InlineData("ALTER TABLE {0} ADD COLUMN planted int")]
    [InlineData("ALTER TABLE {0} OWNER TO staff_app")]
    [InlineData("DROP TABLE {0} CASCADE")]
    [InlineData("TRUNCATE {0} CASCADE")]
    [InlineData("CREATE INDEX planted ON {0} ((1))")]
    public async Task TheAppUserCannotChangeAnyTable(string sql)
    {
        var tables = await Tables();
        Assert.NotEmpty(tables);
        foreach (var table in tables)
        {
            Assert.Equal(Refused, await ErrorFrom(TestDatabase.App, string.Format(sql, $"\"{table}\"")));
        }
    }

    [Fact]
    public async Task TheAppUserCanReadAndUpdateAnAccountButNotAddOrDeleteOne()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var owner = Open(TestDatabase.Migrations);
        var mei = new IdentityUser("mei");
        owner.Users.Add(mei);
        await owner.SaveChangesAsync(cancel);
        try
        {
            await using (var db = Open(TestDatabase.App))
            {
                var found = await db.Users.SingleAsync(user => user.UserName == "mei", cancel);
                db.Entry(found).Property("LastCodeStep").CurrentValue = 1L;
                await db.SaveChangesAsync(cancel);
                Assert.Equal(1, await TestDatabase.Scalar<long>(TestDatabase.Admin,
                    "SELECT \"LastCodeStep\" FROM \"AspNetUsers\""));

                db.Users.Remove(found);
                await AssertRefused(db, cancel);
            }
            await using (var db = Open(TestDatabase.App))
            {
                (await db.Users.SingleAsync(user => user.UserName == "mei", cancel)).PasswordHash = "planted";
                await AssertRefused(db, cancel);
            }
            await using (var db = Open(TestDatabase.App))
            {
                db.Users.Add(new IdentityUser("lin"));
                await AssertRefused(db, cancel);
            }
            Assert.Equal("mei", await TestDatabase.Scalar<string>(TestDatabase.Admin,
                "SELECT string_agg(\"UserName\", ' ') FROM \"AspNetUsers\""));
        }
        finally
        {
            await owner.Users.Where(user => user.Id == mei.Id).ExecuteDeleteAsync(cancel);
        }
    }

    // Every right on every table and column, so an extra one fails too
    [Theory]
    [InlineData("staff_app",
        "AspNetUserClaims SELECT", "AspNetUserTokens SELECT", "AspNetUserTokens.Value UPDATE",
        "AspNetUsers SELECT", "AspNetUsers.LastCodeStep UPDATE",
        "change_log.account_id INSERT", "change_log.action INSERT", "change_log.item_id INSERT", "change_log.item_type INSERT",
        "security_log.account_id INSERT", "security_log.event INSERT", "security_log.result INSERT",
        "sign_in_tries DELETE", "sign_in_tries INSERT", "sign_in_tries SELECT",
        "sign_in_tries.batch UPDATE", "sign_in_tries.last_at UPDATE", "sign_in_tries.tries UPDATE", "sign_in_tries.wait_until UPDATE",
        "staff_sessions DELETE", "staff_sessions INSERT", "staff_sessions SELECT", "staff_sessions.last_used_at UPDATE")]
    [InlineData("staff_accounts",
        "AspNetUserTokens INSERT", "AspNetUserTokens SELECT", "AspNetUserTokens UPDATE",
        "AspNetUsers DELETE", "AspNetUsers INSERT", "AspNetUsers SELECT", "AspNetUsers UPDATE",
        "security_log.account_id INSERT", "security_log.event INSERT", "security_log.result INSERT",
        "sign_in_tries DELETE", "sign_in_tries.who SELECT",
        "staff_sessions DELETE", "staff_sessions.account_id SELECT")]
    [InlineData("staff_cleanup")]
    public async Task AUserHasTheseRightsAndNoOthers(string user, params string[] rights)
    {
        var found = await TestDatabase.Scalar<string[]>(TestDatabase.Admin, $$"""
            SELECT coalesce(array_agg(what || ' ' || privilege_type), '{}') FROM (
                SELECT relname::text AS what, given.* FROM pg_class, aclexplode(relacl) AS given
                WHERE relnamespace = 'public'::regnamespace
                UNION ALL
                SELECT relname || '.' || attname, given.* FROM pg_attribute
                JOIN pg_class ON pg_class.oid = attrelid, aclexplode(attacl) AS given
                WHERE relnamespace = 'public'::regnamespace) AS every
            WHERE grantee IN ('{{user}}'::regrole, 0)
            """);
        Assert.Equal(rights.Order(StringComparer.Ordinal), found.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("SELECT * FROM {0}")]
    [InlineData("DELETE FROM {0}")]
    [InlineData("DROP TABLE {0} CASCADE")]
    public async Task TheCleanupUserCannotTouchAnyTableDirectly(string sql)
    {
        var tables = await Tables();
        Assert.NotEmpty(tables);
        foreach (var table in tables)
        {
            Assert.Equal(Refused, await ErrorFrom(TestDatabase.Cleanup, string.Format(sql, $"\"{table}\"")));
        }
    }

    [Fact]
    public async Task AWrongPasswordIsRefused()
    {
        var wrong = new NpgsqlConnectionStringBuilder(TestDatabase.App) { Password = "wrong" }.ConnectionString;
        Assert.Equal(PostgresErrorCodes.InvalidPassword, await ErrorFrom(wrong, "SELECT 1"));
    }

    private static async Task AssertRefused(StaffDb db, CancellationToken cancel)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(cancel));
        Assert.Equal(Refused, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    private static StaffDb Open(string connection) =>
        new(new DbContextOptionsBuilder<StaffDb>().UseNpgsql(connection).Options);

    private static async Task<string[]> Tables() => await TestDatabase.Scalar<string[]>(TestDatabase.Admin,
        "SELECT coalesce(array_agg(tablename::text), '{}') FROM pg_tables WHERE schemaname = 'public'");

    // Always rolled back, so a statement that wrongly works can't spoil other tests
    private static async Task<string?> ErrorFrom(string connection, string sql)
    {
        try
        {
            await using var open = new NpgsqlConnection(connection);
            await open.OpenAsync();
            await using var transaction = await open.BeginTransactionAsync();
            await using var command = new NpgsqlCommand(sql, open, transaction);
            await command.ExecuteNonQueryAsync();
            return null;
        }
        catch (PostgresException error)
        {
            return error.SqlState;
        }
    }
}
