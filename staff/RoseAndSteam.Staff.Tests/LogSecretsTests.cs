using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// SEC-8: planted secrets must not reach the logs, the app's output or Postgres's
public class LogSecretsTests : LogDatabase
{
    private const string Password = "planted-password-生日";
    private const string Code = "planted-code-482913";
    private const string Token = "planted-token-9f3c";
    private const string Username = "planted-unknown-username";
    private static readonly string[] Secrets = [Password, Code, Token, Username];

    [Fact]
    public async Task WebRequestsLeaveNoSecretsInTheOutput()
    {
        using var output = new Output();
        await using var app = App(output);
        using var client = app.CreateClient();
        var cancel = TestContext.Current.CancellationToken;

        foreach (var path in new[] { "/health", "/sign-in", $"/{Username}/{Token}" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"{path}?username={Username}&password={Uri.EscapeDataString(Password)}&code={Code}&token={Token}")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["username"] = Username,
                    ["password"] = Password,
                    ["code"] = Code,
                    ["token"] = Token,
                }),
            };
            request.Headers.Add("Authorization", $"Bearer {Token}");
            request.Headers.Add("Cookie", $"session={Token}");
            request.Headers.Add("X-Username", Username);
            using var response = await client.SendAsync(request, cancel);
        }

        // Shows the output was being read
        Assert.Contains("Application started", output.Text);
        AssertNoSecrets(output.Text);
        Assert.DoesNotContain(Uri.EscapeDataString(Password), output.Text);
        AssertNoSecrets(string.Join('\n', await Everything()));
    }

    // Someone types their password in the username box, and the code passes it on by mistake
    [Fact]
    public async Task AnAccountThatDoesNotExistIsRefusedWithoutRepeatingIt()
    {
        using var output = new Output();
        await using var app = App(output);
        foreach (var secret in Secrets)
        {
            foreach (var account in new[] { new IdentityUser(secret) { Id = secret }, new IdentityUser(secret) })
            {
                await using var scope = app.Services.CreateAsyncScope();
                var log = scope.ServiceProvider.GetRequiredService<SecurityLog>();
                var error = await Assert.ThrowsAsync<PostgresException>(
                    () => log.Write(SecurityEvent.PasswordChecked, LogResult.Failed, account));
                AssertNoSecrets(error.ToString());
            }
        }

        Assert.Contains("Security log entry not saved: password_checked failed", output.Text);
        AssertNoSecrets(output.Text);
        Assert.Empty(await Rows("id", "security_log"));
        AssertNoSecrets(await PostgresOutput("this account does not exist"));
    }

    [Theory]
    [InlineData("INSERT INTO security_log (event, result) VALUES ($1, 'failed')", "this event is not on the list")]
    [InlineData("INSERT INTO security_log (event, result) VALUES ('signed_out', $1)", "this result is not on the list")]
    [InlineData("INSERT INTO security_log (event, result, account_id) VALUES ('signed_out', 'failed', $1)", "this account does not exist")]
    [InlineData("INSERT INTO change_log (action, item_type, item_id) VALUES ($1, 'a', '1')", "this action is not on the list")]
    [InlineData("INSERT INTO change_log (action, item_type, item_id) VALUES ('added', $1, '1')", "the item type must be a short code")]
    [InlineData("INSERT INTO change_log (action, item_type, item_id) VALUES ('added', 'a', $1)", "the item id must be a short code")]
    [InlineData("INSERT INTO change_log (action, item_type, item_id, account_id) VALUES ('added', 'a', '1', $1)", "this account does not exist")]
    [InlineData("INSERT INTO security_log (account_name) VALUES ($1)", "permission denied for table security_log")]
    [InlineData("INSERT INTO change_log (db_user) VALUES ($1)", "permission denied for table change_log")]
    public async Task ARefusalNeverRepeatsTheValue(string sql, string message)
    {
        // Spaces, and far too long, so it is refused by every column
        foreach (var secret in new[] { $"{Password} !", $"{Password} {new string('x', 1_000_000)}" })
        {
            var error = await Refusal(TestDatabase.App, sql, secret);
            Assert.Equal(message, error.MessageText);
            AssertNoSecrets($"{error} {error.Detail} {error.Hint} {error.Where} {error.InternalQuery}");
        }
        AssertNoSecrets(await PostgresOutput(message));
        Assert.Empty(await Everything());
    }

    [Fact]
    public async Task TheCleanupCommandNeverPrintsItsSettings()
    {
        var wrong = new NpgsqlConnectionStringBuilder(TestDatabase.Cleanup) { Password = Password }.ConnectionString;
        foreach (var connection in new[] { wrong, $"{TestDatabase.Cleanup};{Password}", $"{TestDatabase.Cleanup};{Token}=1", Token, "" })
        {
            var (exitCode, output) = await TestDatabase.Command(connection, "clean-logs");
            Assert.Equal(1, exitCode);
            Assert.StartsWith("The logs were not cleaned", output);
            AssertNoSecrets(output);
        }
        AssertNoSecrets(await PostgresOutput("password authentication failed"));
    }

    [Theory]
    [InlineData(Password)]
    [InlineData("clean-log")]
    [InlineData("clean-logs", Password)]
    public async Task AnUnknownCommandIsRefusedWithoutRepeatingIt(params string[] args)
    {
        var (exitCode, output) = await TestDatabase.Command(TestDatabase.Cleanup, args);
        Assert.Equal(1, exitCode);
        Assert.Equal("Unknown command. The commands are: clean-logs, add-staff, remove-staff, reset-password, reset-2fa", output.Trim());
        Assert.Empty(await Rows("id", "security_log"));
    }

    private static void AssertNoSecrets(string text)
    {
        foreach (var secret in Secrets) Assert.DoesNotContain(secret, text);
    }

    private static async Task<string[]> Everything() =>
        [.. await Rows("security_log::text", "security_log"), .. await Rows("change_log::text", "change_log")];

    // Finding the refusal first shows this is the right output, and that it has caught up
    private static async Task<string> PostgresOutput(string expected)
    {
        var output = await TestDatabase.Compose("logs", "--no-color", "postgres");
        Assert.Contains(expected, output.Output);
        return output.Output;
    }
}
