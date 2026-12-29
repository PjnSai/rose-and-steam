using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Npgsql;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// The real program in a real Linux terminal, which the script command provides. Its
// container can reach the test Postgres and nothing else.
public sealed class AccountTerminalTests : LogDatabase, IAsyncLifetime
{
    // Change the version and digest together
    private const string Image =
        "mcr.microsoft.com/dotnet/aspnet:10.0.15-noble@sha256:446dbac5f41166b69462c29c109999b5bfc893993c4fe112cfe4a25e953272c5";
    private const string Network = $"{TestDatabase.Project}-closed";
    private const string Postgres = $"{TestDatabase.Project}-postgres-1";
    private const string Username = "mei";
    private const string Password = "planted crème brûlée 生日🎂";
    // The start of its SHA-1, from sha1sum, which the breach service would be sent
    private const string HashStart = "17B77";
    // Made for each run, so there is no key in the code
    private static readonly string Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    async ValueTask IAsyncLifetime.InitializeAsync()
    {
        await InitializeAsync();
        // In case an earlier run was killed before it could clean up
        await RemoveNetwork();
        // Here and not in a test, so a slow download can't use up the test's time
        if ((await TestDatabase.Docker("image", "inspect", Image)).ExitCode != 0) await Docker("pull", "--quiet", Image);
        // Internal means no way out of it
        await Docker("network", "create", "--internal", Network);
        await Docker("network", "connect", "--alias", "postgres", Network, Postgres);
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await RemoveNetwork();
        await DisposeAsync();
    }

    // Shown without calling the real service: there is no route out, and its name isn't found
    [Fact]
    public async Task TheContainerReachesPostgresButNotTheInternet()
    {
        using var tool = new Tool("bash", "-c", """
            (exec 3<>/dev/tcp/postgres/5432) && echo postgres reached
            awk '$2 == "00000000"' /proc/net/route | grep . || echo no way out
            getent hosts api.pwnedpasswords.com || echo name not found
            """);
        Assert.Equal(0, await tool.Finish());
        Assert.Equal(["postgres reached", "no way out", "name not found"], tool.Text.Trim().Split('\n'));
    }

    [Fact]
    public async Task Reset2FaAndRemoveStaffWorkInARealTerminal()
    {
        var mei = await AddMei();

        using (var tool = InTerminal("reset-2fa"))
        {
            await tool.Type("Username", Username);
            Assert.True(await tool.Finish() == 0, tool.Text);
            Assert.Matches(@"\b[A-Z2-7]{4}( [A-Z2-7]{4}){7}\b", tool.Text);
            Assert.Matches(@"\b[2-9A-Z]{4}(-[2-9A-Z]{4}){5}\b", tool.Text);
        }
        using (var tool = InTerminal("remove-staff"))
        {
            await tool.Type("Username", Username);
            await tool.Type("again", Username);
            Assert.True(await tool.Finish() == 0, tool.Text);
        }

        Assert.Equal(
            [$"two_factor_reset succeeded staff_accounts {mei} mei", $"account_removed succeeded staff_accounts {mei} mei"],
            await Rows("event, result, db_user, account_id, account_name", "security_log"));
        Assert.Equal(0, await Accounts());
    }

    [Fact]
    public async Task WithTheBreachServiceOutOfReachNoAccountIsMadeAndThePasswordIsNotShown()
    {
        using var tool = InTerminal("add-staff");
        await tool.Type("Username", Username);
        await tool.Type("Password", Password);
        await tool.Type("again", Password);

        Assert.Equal(1, await tool.Finish());
        Assert.Contains("The breached password check didn't work", tool.Text);
        // The terminal repeats what is typed, so a password left out was really hidden
        Assert.Contains(Username, tool.Text);
        foreach (var secret in new[] { Password, "planted", "生", HashStart, Key }) Assert.DoesNotContain(secret, tool.Text);
        Assert.Equal(0, await Accounts());
        Assert.Empty(await Rows("id", "security_log"));
    }

    // Backspace takes back a whole emoji, so both entries are the same 14 characters
    [Fact]
    public async Task BackspaceWorksInAHiddenAnswer()
    {
        using var tool = InTerminal("add-staff");
        await tool.Type("Username", Username);
        await tool.Type("Password", "short password🎂\u007f");
        await tool.Type("again", "short password");

        Assert.Equal(1, await tool.Finish());
        Assert.Contains("A password is 15 to 128 characters.", tool.Text);
    }

    [Theory]
    [InlineData("add-staff", "Username", "Password", "again")]
    [InlineData("remove-staff", "Username", "again")]
    [InlineData("reset-password", "Username", "Password", "again")]
    public async Task CtrlCAtTheLastQuestionChangesNothing(string command, params string[] questions)
    {
        if (command != "add-staff") await AddMei();
        var before = await Accounts();

        using var tool = InTerminal(command);
        foreach (var question in questions[..^1])
        {
            await tool.Type(question, question == "Password" ? Password : Username);
        }
        await tool.Press(questions[^1], "\u0003");

        Assert.NotEqual(0, await tool.Finish());
        Assert.DoesNotContain("planted", tool.Text);
        Assert.Equal(before, await Accounts());
        Assert.Empty(await Rows("id", "security_log"));
    }

    [Theory]
    [InlineData("add-staff")]
    [InlineData("remove-staff")]
    [InlineData("reset-password")]
    [InlineData("reset-2fa")]
    public async Task ItStopsIfEitherItsInputOrItsOutputIsNotATerminal(string command)
    {
        foreach (var redirect in new[] { "< /dev/null", "| cat" })
        {
            using var tool = new Tool("script", "-qec", $"bash -o pipefail -c '{Staff} {command} {redirect}'", "-E", "always", "/dev/null");
            Assert.Equal(1, await tool.Finish());
            Assert.Contains("needs a real terminal", tool.Text);
            Assert.DoesNotContain("Username", tool.Text);
        }
    }

    private const string Staff = "dotnet /app/RoseAndSteam.Staff.dll";

    // Without "always", script turns the terminal's echo off, which would hide a fault
    private static Tool InTerminal(string command) =>
        new("script", "-qec", $"{Staff} {command}", "-E", "always", "/dev/null");

    private static async Task<string> AddMei()
    {
        var mei = new Microsoft.AspNetCore.Identity.IdentityUser(Username) { NormalizedUserName = "MEI" };
        await using var db = Open(TestDatabase.Migrations);
        db.Users.Add(mei);
        await db.SaveChangesAsync();
        return mei.Id;
    }

    private static Task<long> Accounts() =>
        TestDatabase.Scalar<long>(TestDatabase.Admin, "SELECT count(*) FROM \"AspNetUsers\"");

    private static async Task Docker(params string[] args)
    {
        var (exitCode, output) = await TestDatabase.Docker(args);
        Assert.True(exitCode == 0, output);
    }

    // Each fails if there is nothing to remove, which is fine
    private static async Task RemoveNetwork()
    {
        await TestDatabase.Docker("network", "disconnect", "--force", Network, Postgres);
        await TestDatabase.Docker("network", "rm", Network);
    }

    // A container that is typed into as it runs
    private sealed class Tool : IDisposable
    {
        private readonly string name = $"{TestDatabase.Project}-tool-{Guid.NewGuid():N}";
        private readonly Process process;
        private readonly StringBuilder text = new();
        private readonly Task reading;
        private readonly CancellationTokenSource limit = new(TimeSpan.FromSeconds(60));
        private int answered;

        public Tool(params string[] command)
        {
            var app = Path.Combine(TestDatabase.Root, "staff", "RoseAndSteam.Staff", "bin", "Debug", "net10.0");
            var start = new ProcessStartInfo("docker",
            [
                "run", "--rm", "--interactive", "--name", name, "--network", Network,
                "--mount", $"type=bind,source={app},target=/app,readonly",
                // No value, so docker takes each from its own settings and not the command line
                "--env", "ConnectionStrings__Accounts", "--env", "TwoFactor__Key",
                // So that a web client which can print its addresses would
                "--env", "Logging__LogLevel__Default=Trace",
                Image, .. command,
            ])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            start.Environment["ConnectionStrings__Accounts"] =
                new NpgsqlConnectionStringBuilder(TestDatabase.Accounts) { Host = "postgres", Port = 5432 }.ConnectionString;
            start.Environment["TwoFactor__Key"] = Key;
            process = Process.Start(start)!;
            reading = Task.WhenAll(Read(process.StandardOutput), Read(process.StandardError));
        }

        public string Text
        {
            get { lock (text) return text.ToString().ReplaceLineEndings("\n"); }
        }

        public Task Type(string question, string answer) => Press(question, $"{answer}\n");

        // Waits for the question, as a person would, looking only past the last answer
        public async Task Press(string question, string keys)
        {
            while (!Text[answered..].Contains(question))
            {
                Assert.False(reading.IsCompleted, Text);
                await Task.Delay(50, limit.Token);
            }
            // The question is printed just before the tool starts reading
            await Task.Delay(300, limit.Token);
            answered = Text.Length;
            await process.StandardInput.WriteAsync(keys);
            await process.StandardInput.FlushAsync(limit.Token);
        }

        public async Task<int> Finish()
        {
            await process.WaitForExitAsync(limit.Token);
            await reading;
            return process.ExitCode;
        }

        public void Dispose()
        {
            if (!process.HasExited)
            {
                using var stop = Process.Start(new ProcessStartInfo("docker", ["rm", "--force", name]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
                stop.WaitForExit(TimeSpan.FromSeconds(20));
            }
            process.Dispose();
            limit.Dispose();
        }

        private async Task Read(StreamReader stream)
        {
            var buffer = new char[1024];
            while (await stream.ReadAsync(buffer, limit.Token) is var read and > 0)
            {
                lock (text) text.Append(buffer, 0, read);
            }
        }
    }
}
