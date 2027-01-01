using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// One database for every class that needs it, so those classes run one at a time
[CollectionDefinition(TestDatabase.Shared)]
public sealed class SharedDatabase : ICollectionFixture<TestDatabase>;

// A temporary Postgres from docker-compose.yml, with its own project name, port
// and volume, so it never meets the local database. Removed even if a test fails.
public sealed class TestDatabase : IAsyncLifetime
{
    public const string Shared = "database";
    public const string Project = "rose-and-steam-test";

    public static readonly string Root = FindRoot();
    private static readonly Dictionary<string, string> Settings = ReadSettings();

    public long TablesAfterAppStarted { get; private set; }
    public (int ExitCode, string Output) MigrationAsApp { get; private set; }
    public (int ExitCode, string Output) Migration { get; private set; }

    public static string Admin => Connection("postgres", "POSTGRES_PASSWORD");
    public static string Migrations => Connection("staff_migrations", "MIGRATIONS_PASSWORD");
    public static string App => Connection("staff_app", "APP_PASSWORD");
    public static string Cleanup => Connection("staff_cleanup", "CLEANUP_PASSWORD");
    public static string Accounts => Connection("staff_accounts", "ACCOUNTS_PASSWORD");

    public async ValueTask InitializeAsync()
    {
        // In case an earlier run was killed before it could clean up
        await Remove();
        try
        {
            var up = await Compose("up", "--detach", "--wait", "--wait-timeout", "90");
            Assert.True(up.ExitCode == 0, up.Output);

            // Before any migration, and as the one user who could run them, so
            // tables would appear if starting the app made any
            await using (var app = new WebApplicationFactory<Program>().WithWebHostBuilder(
                host => host.UseSetting("ConnectionStrings:App", Migrations)))
            {
                using var client = app.CreateClient();
                (await client.GetAsync("/health")).EnsureSuccessStatusCode();
            }
            TablesAfterAppStarted = await Scalar<long>(
                Admin, "SELECT count(*) FROM pg_tables WHERE schemaname = 'public'");

            MigrationAsApp = await Migrate(App);
            Migration = await Migrate(Migrations);
        }
        catch
        {
            await Remove();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        var down = await Remove();
        Assert.True(down.ExitCode == 0, down.Output);
    }

    public static async Task<T> Scalar<T>(string connection, string sql)
    {
        await using var open = new NpgsqlConnection(connection);
        await open.OpenAsync();
        await using var command = new NpgsqlCommand(sql, open);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    public static Task<(int ExitCode, string Output)> Compose(params string[] args) =>
        Docker(["compose", "--project-name", Project,
            "--env-file", Path.Combine(Root, ".env.test"), .. args]);

    public static Task<(int ExitCode, string Output)> Docker(params string[] args) => Run("docker", args, []);

    // The same way the owner runs it
    public static Task<(int ExitCode, string Output)> Command(string cleanupConnection, params string[] args) =>
        Run("dotnet", ["run", "--no-build", "--project", "RoseAndSteam.Staff", "--", .. args],
            new() { ["ConnectionStrings__Cleanup"] = cleanupConnection });

    // null means no key at all. Port 0 is any free one, in case the app does start.
    public static Task<(int ExitCode, string Output)> Web(string? key) =>
        Run("dotnet", ["run", "--no-build", "--project", "RoseAndSteam.Staff", "--", "--urls", "http://127.0.0.1:0"],
            key is null ? [] : new() { [TwoFactorKey.Setting] = key }, TimeSpan.FromSeconds(30));

    // With exactly these settings
    public static Task<(int ExitCode, string Output)> Web(Dictionary<string, string> settings) =>
        Run("dotnet", ["run", "--no-build", "--project", "RoseAndSteam.Staff", "--", "--urls", "http://127.0.0.1:0"],
            settings, TimeSpan.FromSeconds(30));

    private static Task<(int ExitCode, string Output)> Remove() => Compose("down", "--volumes", "--timeout", "5");

    // to is the last migration to keep, or null for all of them
    public static Task<(int ExitCode, string Output)> Migrate(string connection, string? to = null) =>
        Run("dotnet", ["ef", "database", "update", .. to is null ? Array.Empty<string>() : [to],
            "--no-build", "--project", "RoseAndSteam.Staff"],
            new() { ["ConnectionStrings__Migrations"] = connection });

    private static async Task<(int ExitCode, string Output)> Run(
        string program, string[] args, Dictionary<string, string> environment, TimeSpan? longest = null)
    {
        var start = new ProcessStartInfo(program, args)
        {
            WorkingDirectory = program == "dotnet" ? Path.Combine(Root, "staff") : Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // A shell variable would win over the test file
        foreach (var name in Settings.Keys) start.Environment.Remove(name);
        // So that a command which needs one without saying so fails here
        foreach (var name in TestSettings.All.Keys.Append(TwoFactorKey.Setting)) start.Environment.Remove(name);
        foreach (var (name, value) in environment) start.Environment[name] = value;

        using var process = Process.Start(start)!;
        using var limit = new CancellationTokenSource(longest ?? TimeSpan.FromMinutes(4));
        var output = process.StandardOutput.ReadToEndAsync(limit.Token);
        var errors = process.StandardError.ReadToEndAsync(limit.Token);
        try
        {
            await process.WaitForExitAsync(limit.Token);
            return (process.ExitCode, await output + await errors);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{program} {string.Join(' ', args)} took too long");
        }
    }

    // No pooling, so no test holds a connection open for the next
    private static string Connection(string user, string password) => new NpgsqlConnectionStringBuilder
    {
        Host = "127.0.0.1",
        Port = int.Parse(Settings["POSTGRES_PORT"]),
        Database = "rose_and_steam",
        Username = user,
        Password = Settings[password],
        Pooling = false,
    }.ConnectionString;

    private static Dictionary<string, string> ReadSettings() =>
        File.ReadLines(Path.Combine(Root, ".env.test"))
            .Where(line => line.Contains('=') && !line.StartsWith('#'))
            .Select(line => line.Split('=', 2))
            .ToDictionary(pair => pair[0].Trim(), pair => pair[1].Trim());

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "docker-compose.yml")))
        {
            folder = folder.Parent ?? throw new FileNotFoundException("docker-compose.yml");
        }
        return folder.FullName;
    }
}
