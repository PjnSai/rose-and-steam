using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using RoseAndSteam.Staff.Data;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// What the log tests share. Each test starts and ends with empty logs, no accounts and
// no wrong tries.
[Collection(TestDatabase.Shared)]
public abstract class LogDatabase : IAsyncLifetime
{
    public ValueTask InitializeAsync() => Empty();

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await Empty();
    }

    private static async ValueTask Empty()
    {
        await Execute(TestDatabase.Admin, "DELETE FROM \"AspNetUsers\"");
        await Execute(TestDatabase.Admin, "TRUNCATE security_log, change_log");
        await ForgetTries();
    }

    // For tests that need more wrong tries than one address or account is allowed
    protected static Task ForgetTries() => Execute(TestDatabase.Admin, "DELETE FROM sign_in_tries");

    protected static StaffDb Open(string connection) =>
        new(new DbContextOptionsBuilder<StaffDb>().UseNpgsql(connection).Options);

    protected static async Task<IdentityUser> AddAccount(string name)
    {
        await using var db = Open(TestDatabase.Migrations);
        var account = new IdentityUser(name);
        db.Users.Add(account);
        await db.SaveChangesAsync();
        return account;
    }

    // Values go as parameters, $1 and up, as the app sends them
    protected static async Task Execute(string connection, string sql, params object[] values)
    {
        await using var open = new NpgsqlConnection(connection);
        await open.OpenAsync();
        await Execute(open, sql, values);
    }

    protected static async Task Execute(NpgsqlConnection open, string sql, params object[] values)
    {
        await using var command = new NpgsqlCommand(sql, open);
        foreach (var value in values) command.Parameters.Add(new() { Value = value });
        await command.ExecuteNonQueryAsync();
    }

    // Asks for everything Postgres says about the error, to search it for secrets
    protected static async Task<PostgresException> Refusal(string connection, string sql, params object[] values)
    {
        var detailed = new NpgsqlConnectionStringBuilder(connection) { IncludeErrorDetail = true }.ConnectionString;
        return await Assert.ThrowsAsync<PostgresException>(() => Execute(detailed, sql, values));
    }

    // One text for each row, in the order they were added
    protected static Task<string[]> Rows(string columns, string table) => TestDatabase.Scalar<string[]>(
        TestDatabase.Admin,
        $"SELECT coalesce(array_agg(concat_ws(' ', {columns}) ORDER BY id), '{{}}') FROM {table}");

    protected static WebApplicationFactory<Program> App(Output output) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
            .UseSetting("ConnectionStrings:App", TestDatabase.App)
            .ConfigureLogging(logging => logging.AddProvider(output)));

    // Receives what the app's console would, after the same filters
    protected sealed class Output : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> lines = new();

        public string Text => string.Join('\n', lines);

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Dispose() { }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            lines.Enqueue($"{logLevel}: {formatter(state, exception)} {exception}");
    }

    protected sealed class LoggerFor(Output output) : ILogger<SecurityLog>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => output.Log(logLevel, eventId, state, exception, formatter);
    }
}
