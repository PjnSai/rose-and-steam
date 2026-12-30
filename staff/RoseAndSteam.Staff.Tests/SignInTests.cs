using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using RoseAndSteam.Staff.Data;
using RoseAndSteam.Staff.Pages;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// The password page, with a real Postgres
public partial class SignInTests : LogDatabase
{
    private const string Password = "planted café password 生日";
    private const string Wrong = "The username or password is wrong.";
    // On the code page, which is where a right password leads
    private const string Accepted = "<h1>Enter your code</h1>";

    [Theory]
    [InlineData("mei", Password)]
    [InlineData("MEI", Password)]
    // The same accent typed as two characters
    [InlineData("mei", "planted cafe\u0301 password 生日")]
    public async Task TheRightPasswordIsAcceptedAndLogged(string username, string typed)
    {
        var mei = await AddMei();
        await using var app = App();
        using var client = SecureClient(app);

        var (status, page) = await SignIn(client, username, typed);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains(Accepted, page);
        Assert.DoesNotContain(Wrong, page);
        Assert.Equal([$"password_checked succeeded staff_app {mei.Id} mei"], await Log());
    }

    // The account commands allow this one, and .NET turns a field of spaces into nothing
    [Fact]
    public async Task APasswordOfSpacesIsReadAsTyped()
    {
        var spaces = new string(' ', 15);
        await AddMei(spaces);
        await using var app = App();
        using var client = SecureClient(app);

        Assert.Contains(Accepted, (await SignIn(client, "mei", spaces)).Page);
        Assert.Contains(Wrong, (await SignIn(client, "mei", spaces + " ")).Page);
    }

    // STAFF-2: a password alone is not a session
    [Fact]
    public async Task TheRightPasswordAloneOpensNothing()
    {
        await AddMei();
        await using var app = App();
        using var client = SecureClient(app, followRedirects: false);
        var fields = await Form(client, "mei", Password);

        using var response = await client.PostAsync("/sign-in", new FormUrlEncodedContent(fields), Cancel);

        Assert.Equal("/sign-in/code", response.Headers.Location?.OriginalString);
        Assert.StartsWith("__Host-staff-password=", Assert.Single(response.Headers.GetValues("Set-Cookie")));
        Assert.Contains(Accepted, await client.GetStringAsync("/sign-in/code", Cancel));
        // CodeTests tries it on every other route too
        using var home = await client.GetAsync("/", Cancel);
        Assert.Equal(HttpStatusCode.Redirect, home.StatusCode);
    }

    // Part of SEC-3. Waits, paused codes and the bot check are in WaitTests.
    [Fact]
    public async Task EveryFailureLooksTheSameAndIsLoggedWithoutAnUnknownName()
    {
        var mei = await AddMei();
        await using var app = App();
        using var client = app.CreateClient();
        var pages = new List<string>();

        foreach (var (username, password) in new[]
        {
            ("mei", "planted wrong password"),
            ("planted-unknown", Password),
            ("planted-unknown", "planted wrong password"),
            // The password in the wrong box, and names that no account can have
            (Password, ""),
            ("", ""),
            ("mei ", Password),
            ("mei", ""),
            // Right except for its case, and over the longest allowed
            ("mei", Password.ToUpperInvariant()),
            ("mei", new string('x', 129)),
        })
        {
            await ForgetTries();
            var (status, page) = await SignIn(client, username, password);
            Assert.Equal(HttpStatusCode.OK, status);
            pages.Add(page);
        }

        Assert.Contains(Wrong, pages[0]);
        Assert.Single(pages.Distinct());
        Assert.DoesNotContain("mei", pages[0]);
        Assert.DoesNotContain("planted", pages[0]);
        var known = $"password_checked failed staff_app {mei.Id} mei";
        const string unknown = "password_checked failed staff_app";
        Assert.Equal([known, unknown, unknown, unknown, unknown, unknown, known, known, known], await Log());
    }

    // .NET refuses the whole form, before the page sees it. Postgres can't hold one either.
    [Theory]
    [InlineData("mei\0", Password)]
    [InlineData("mei", Password + "\0")]
    public async Task AFormWithANullCharacterIsRefused(string username, string password)
    {
        await AddMei();
        await using var app = App();
        using var client = app.CreateClient();

        var (status, page) = await SignIn(client, username, password);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        AssertErrorPage(page);
        Assert.Empty(await Log());
    }

    // The first two arrive as the character for "can't be read". .NET leaves the third
    // as the text %FF, so it is only a wrong password.
    [Theory]
    [InlineData("%EF%BF%BD")]
    [InlineData("\u00ff")]
    [InlineData("%FF")]
    public async Task APasswordThatCannotBeReadIsWrong(string unreadable)
    {
        await AddMei();
        await using var app = App();
        using var client = app.CreateClient();
        var token = (await Form(client, "", ""))["__RequestVerificationToken"];
        var body = $"__RequestVerificationToken={Uri.EscapeDataString(token)}&username=mei&password=planted{unreadable}planted-password";

        using var response = await client.PostAsync("/sign-in", AsForm(body), Cancel);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Wrong, await response.Content.ReadAsStringAsync(Cancel));
    }

    // Made on first use, it would make the first unknown username after a restart take
    // twice as long as a known one
    [Fact]
    public async Task TheMadeUpHashExistsBeforeAnyRequest()
    {
        ServiceDescriptor? hash = null;
        await using var app = App().WithWebHostBuilder(host => host.ConfigureTestServices(
            services => hash = Assert.Single(services, service => service.ServiceType == typeof(NobodysHash))));
        app.StartServer();

        // An instance is already made. A type or a function would be used later.
        var made = Assert.IsType<NobodysHash>(hash?.ImplementationInstance);
        Assert.Same(made, app.Services.GetRequiredService<NobodysHash>());
    }

    [Fact]
    public async Task TheMadeUpHashCostsTheSameAsARealOne()
    {
        var mei = await AddMei();
        await using var app = App();
        var madeUp = Convert.FromBase64String(app.Services.GetRequiredService<NobodysHash>().Value);
        var real = Convert.FromBase64String(mei.PasswordHash!);

        // Identity's format: a version, then the method, rounds and salt size, 4 bytes each
        Assert.Equal(1, madeUp[0]);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(madeUp.AsSpan(1)));
        Assert.Equal(220_000u, BinaryPrimitives.ReadUInt32BigEndian(madeUp.AsSpan(5)));
        Assert.Equal(real[..13], madeUp[..13]);
        Assert.Equal(real.Length, madeUp.Length);
    }

    // With a damaged one in its place, only an unknown username can fail
    [Fact]
    public async Task AnUnknownUsernameIsCheckedAgainstTheMadeUpHash()
    {
        await AddMei();
        await using var app = App().WithWebHostBuilder(host => host.ConfigureTestServices(
            services => services.AddSingleton(new NobodysHash("!"))));
        using var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await SignIn(client, "mei", "planted wrong password")).Status);
        Assert.Equal(HttpStatusCode.InternalServerError, (await SignIn(client, "lin", "planted wrong password")).Status);
        Assert.Equal(HttpStatusCode.InternalServerError, (await SignIn(client, "x", "planted wrong password")).Status);
    }

    // .NET prepares to read an account when it first finds one. Left to the first
    // sign-in after a restart, that made a known username slower.
    [Fact]
    public async Task AnAccountIsReadAsASignInDoesBeforeAnyRequest()
    {
        var mei = await AddMei();
        using var output = new Output();
        var reads = new Reads();
        await using var app = App(output).WithWebHostBuilder(host => host.ConfigureTestServices(
            services => services.ConfigureDbContext<StaffDb>(options => options.AddInterceptors(reads))));
        using var client = app.CreateClient();

        Assert.Equal(["mei"], reads.Accounts);
        var practice = reads.Queries.Last();
        Assert.Empty(await Log());
        foreach (var secret in new[] { "mei", "MEI", mei.Id, mei.PasswordHash! }) Assert.DoesNotContain(secret, output.Text);

        reads.Queries.Clear();
        await SignIn(client, "mei", "planted wrong password");
        Assert.Equal(practice, reads.Queries.First());
    }

    [Theory]
    [InlineData("Port=1", "System.")]
    [InlineData("Password=planted-wrong", "Npgsql.PostgresException 28P01")]
    [InlineData("Password=planted-first;planted-second=1", "System.")]
    [InlineData("SILENT", "System.")]
    // Working, but with no accounts yet
    [InlineData("", null)]
    public async Task TheAppStartsWhateverTheDatabaseDoes(string settings, string? printed)
    {
        // Takes the connection and never answers
        using var silent = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        if (settings == "SILENT") settings = $"Port={((IPEndPoint)silent.LocalEndpoint).Port};Timeout=60";
        using var output = new Output();
        await using var app = App(output).WithWebHostBuilder(
            host => host.UseSetting("ConnectionStrings:App", $"{TestDatabase.App};{settings}"));
        var watch = Stopwatch.StartNew();

        using var client = app.CreateClient();
        using var health = await client.GetAsync("/health", Cancel);

        // The lookup may take 5 seconds, and the rest is starting
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(12), $"It took {watch.Elapsed}");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.DoesNotContain("planted", output.Text);
        if (printed is null) Assert.DoesNotContain("practice", output.Text);
        else Assert.Contains($"The practice lookup failed: {printed}", output.Text);
        Assert.Empty(await Log());
    }

    // Nearly all the time is the hash, so leaving it out for an unknown name would show
    [Fact]
    public async Task AnUnknownUsernameTakesAboutAsLongAsAWrongPassword()
    {
        await AddMei();
        await using var app = App();
        using var client = app.CreateClient();
        await SignIn(client, "mei", "planted warm up");
        await SignIn(client, "lin", "planted warm up");

        List<double> wrong = [], unknown = [];
        for (var i = 0; i < 9; i++)
        {
            wrong.Add(await Time("mei"));
            unknown.Add(await Time("lin"));
        }

        var ratio = unknown.Order().ElementAt(4) / wrong.Order().ElementAt(4);
        Assert.True(ratio is > 0.5 and < 2, $"An unknown username took {ratio:0.00} times as long");

        async Task<double> Time(string username)
        {
            await ForgetTries();
            var fields = await Form(client, username, "planted wrong password");
            var watch = Stopwatch.StartNew();
            using var response = await client.PostAsync("/sign-in", new FormUrlEncodedContent(fields), Cancel);
            return watch.Elapsed.TotalMilliseconds;
        }
    }

    // Addresses are kept in histories and logs, so a password in one must not work
    [Fact]
    public async Task APasswordInTheAddressIsIgnored()
    {
        await AddMei();
        await using var app = App();
        using var client = app.CreateClient();
        var address = $"/sign-in?username=mei&password={Uri.EscapeDataString(Password)}";
        var token = (await Form(client, "", ""))["__RequestVerificationToken"];

        // With the rest of the form left out, then with only the password left out
        foreach (var fields in new Dictionary<string, string>[]
        {
            new() { ["__RequestVerificationToken"] = token },
            new() { ["__RequestVerificationToken"] = token, ["username"] = "mei" },
            new() { ["__RequestVerificationToken"] = token, ["username"] = "mei", ["password"] = "" },
        })
        {
            using var response = await client.PostAsync(address, new FormUrlEncodedContent(fields), Cancel);
            Assert.Contains(Wrong, await response.Content.ReadAsStringAsync(Cancel));
        }
    }

    [Fact]
    public async Task AFormFromAnotherSiteIsRefusedAndNotChecked()
    {
        await AddMei();
        await using var app = App();
        using var client = app.CreateClient();
        var fields = await Form(client, "mei", Password);

        foreach (var token in new string?[] { null, "planted" })
        {
            fields.Remove("__RequestVerificationToken");
            if (token is not null) fields["__RequestVerificationToken"] = token;
            using var response = await client.PostAsync("/sign-in", new FormUrlEncodedContent(fields), Cancel);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            AssertErrorPage(await response.Content.ReadAsStringAsync(Cancel));
        }
        Assert.Empty(await Log());
    }

    // On a real port, as the test server has no size limit. 8 KB is 8,192 bytes.
    [Fact]
    public async Task AFormOfUpTo8KbIsRead()
    {
        await AddMei();
        await using var app = App();
        app.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        app.StartServer();
        // Our own, as the one .NET's test library makes for a real port follows redirects
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = app.ClientOptions.BaseAddress };

        Assert.Equal((HttpStatusCode.Redirect, true), await Send(8192));
        Assert.Equal((HttpStatusCode.BadRequest, false), await Send(8193));
        // The token in a header lets the form past the forgery check unread
        Assert.Equal((HttpStatusCode.BadRequest, false), await Send(8193, tokenInHeader: true));
        Assert.Single(await Log());

        async Task<(HttpStatusCode, bool)> Send(int size, bool tokenInHeader = false)
        {
            var fields = await Form(client, "mei", Password);
            var body = await new FormUrlEncodedContent(fields).ReadAsStringAsync(Cancel) + "&more=";
            using var request = new HttpRequestMessage(HttpMethod.Post, "/sign-in") { Content = AsForm(body.PadRight(size, 'x')) };
            if (tokenInHeader) request.Headers.Add("RequestVerificationToken", fields["__RequestVerificationToken"]);
            using var response = await client.SendAsync(request, Cancel);
            return (response.StatusCode, response.Headers.Location?.OriginalString == "/sign-in/code");
        }
    }

    [Fact]
    public async Task EveryReplyHasTheSecurityHeaders()
    {
        await using var app = App();
        using var client = app.CreateClient(new() { AllowAutoRedirect = false });
        await Hide(async () =>
        {
            foreach (var path in new[] { "/sign-in", "/", "/health", "/staff.css", "/nothing-here" })
            {
                using var response = await client.GetAsync(path, Cancel);
                AssertHeaders(response);
            }
            var fields = await Form(client, "mei", Password);
            using var failed = await client.PostAsync("/sign-in", new FormUrlEncodedContent(fields), Cancel);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            AssertHeaders(failed);
        });
    }

    // .NET's own error page for developers repeats the form, the cookies and the
    // code, and turns itself on in Development
    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    [InlineData("Production")]
    [InlineData("Planted")]
    public async Task AForcedFailureShowsNothingInAnyEnvironment(string environment)
    {
        await AddMei();
        var off = new NpgsqlConnectionStringBuilder(TestDatabase.App) { Port = 1, Timeout = 2 }.ConnectionString;
        foreach (var connection in new[] { off, $"{TestDatabase.App};planted=1", "" })
        {
            await AssertFailsPlainly(environment, connection, "mei", Password);
        }

        // A fault in the log must not tell a right password from a wrong one
        await Hide(async () =>
        {
            var right = await AssertFailsPlainly(environment, TestDatabase.App, "mei", Password);
            var wrong = await AssertFailsPlainly(environment, TestDatabase.App, "mei", "planted wrong password");
            var unknown = await AssertFailsPlainly(environment, TestDatabase.App, "planted-unknown", Password);
            Assert.Equal(right, wrong);
            Assert.Equal(right, unknown);
        });
    }

    // The sender's mistake, so not a fault of the app's. The token is in a header, as
    // the forgery check would refuse these first.
    [Theory]
    [InlineData("application/json", "{\"username\":\"mei\",\"password\":\"planted\"}")]
    [InlineData("text/planted", "planted")]
    [InlineData("multipart/form-data", "planted")]
    [InlineData("multipart/form-data; boundary=planted", "planted")]
    [InlineData("application/x-www-form-urlencoded", "MANY")]
    [InlineData("application/x-www-form-urlencoded", "LONG")]
    [InlineData(null, "")]
    public async Task AMalformedFormIsRefusedAndNotRepeated(string? type, string body)
    {
        using var output = new Output();
        await using var app = App(output);
        using var client = app.CreateClient();
        body = body switch
        {
            "MANY" => string.Join('&', Enumerable.Range(0, 1100).Select(i => $"planted{i}=")),
            "LONG" => new string('p', 5000) + "planted=1",
            _ => body,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/sign-in") { Content = new ByteArrayContent(Encoding.ASCII.GetBytes(body)) };
        if (type is not null) request.Content.Headers.TryAddWithoutValidation("Content-Type", type);
        request.Headers.Add("RequestVerificationToken", (await Form(client, "", ""))["__RequestVerificationToken"]);

        using var response = await client.SendAsync(request, Cancel);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertErrorPage(await response.Content.ReadAsStringAsync(Cancel));
        Assert.Contains("Application started", output.Text);
        Assert.DoesNotContain("planted", output.Text);
        Assert.Empty(await Log());
    }

    // The database library's messages repeat its settings, and a password with ; in it
    // is read as more settings
    [Theory]
    [InlineData("Password=planted-first;planted-second=1", "A request failed: System.Collections.Generic.KeyNotFoundException")]
    [InlineData("planted", "A request failed: System.ArgumentException")]
    [InlineData("Password=planted-wrong", "A request failed: Npgsql.PostgresException 28P01")]
    [InlineData("Host=planted-host.invalid;Timeout=2", "A request failed: System.Net.Sockets.SocketException")]
    public async Task AFaultInTheSettingsIsLoggedWithoutThem(string settings, string expected)
    {
        using var output = new Output();
        await using var app = App(output).WithWebHostBuilder(
            host => host.UseSetting("ConnectionStrings:App", $"{TestDatabase.App};{settings}"));
        using var client = app.CreateClient();

        var (status, page) = await SignIn(client, "planted-name", "planted password");

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        AssertErrorPage(page);
        Assert.Contains(expected, output.Text);
        Assert.DoesNotContain("planted", output.Text);
    }

    // SEC-8, for this step's form
    [Fact]
    public async Task NoSignInLeavesASecretAnywhere()
    {
        var mei = await AddMei();
        using var output = new Output();
        await using var app = App(output);
        using var client = app.CreateClient();
        var pages = new List<string>();
        async Task Try(string username, string password)
        {
            pages.Add((await SignIn(client, username, password, "?planted-address=1")).Page);
        }

        await Try("mei", Password);
        await Try("mei", "planted-wrong-password");
        await Try("planted-wrong-password", "planted-unknown-name");
        await Try("planted-unknown-name\0", Password);
        await Hide(async () =>
        {
            await Try("mei", Password);
            await Try("planted-unknown-name", "planted-wrong-password");
        });

        // Shows each output was being read, and that Postgres's has caught up
        Assert.Contains("Security log entry not saved: password_checked succeeded", output.Text);
        var postgres = (await TestDatabase.Compose("logs", "--no-color", "postgres")).Output;
        Assert.Contains("relation \"public.security_log\" does not exist", postgres);
        var rows = await Rows("security_log::text", "security_log");
        // The null character is refused before the check
        Assert.Equal(3, rows.Length);

        foreach (var secret in new[]
        {
            Password, Uri.EscapeDataString(Password), WebUtility.UrlEncode(Password), WebUtility.HtmlEncode(Password),
            "planted-wrong-password", "planted-unknown-name", "planted-address", mei.PasswordHash!,
        })
        {
            Assert.All([.. pages, .. rows, output.Text, postgres], text => Assert.DoesNotContain(secret, text));
        }
    }

    // The program itself, started with the settings staff/local.ps1 gives it, on a PC
    // where every other setting says to listen elsewhere and show errors in full.
    // [::1] is this computer too, so a failure here opens nothing to the network.
    [Fact]
    public async Task TheLocalWebCommandListensOnlyOn127001AndShowsNoDetails()
    {
        var script = await File.ReadAllTextAsync(Path.Combine(TestDatabase.Root, "staff", "local.ps1"), Cancel);
        var given = Assert.Single(LocalWebArguments.Matches(script)).Groups[1].Value;
        int[] ports = [.. Enumerable.Range(0, 5).Select(_ => FreePort())];
        var start = new ProcessStartInfo("dotnet",
            $"run --no-build --project RoseAndSteam.Staff -- {given.Replace(":5080", $":{ports[0]}")}")
        {
            WorkingDirectory = Path.Combine(TestDatabase.Root, "staff"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var (name, value) in new Dictionary<string, string>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Development",
            ["DOTNET_ENVIRONMENT"] = "Development",
            ["ASPNETCORE_DETAILEDERRORS"] = "true",
            ["ASPNETCORE_URLS"] = $"http://[::1]:{ports[1]}",
            ["DOTNET_URLS"] = $"http://[::1]:{ports[1]}",
            ["URLS"] = $"http://[::1]:{ports[1]}",
            ["ASPNETCORE_HTTP_PORTS"] = $"{ports[2]}",
            ["HTTP_PORTS"] = $"{ports[2]}",
            ["Kestrel__Endpoints__Planted__Url"] = $"http://[::1]:{ports[3]}",
            ["ASPNETCORE_Kestrel__Endpoints__Other__Url"] = $"http://[::1]:{ports[4]}",
            ["ASPNETCORE_PREFERHOSTINGURLS"] = "false",
            ["PREFERHOSTINGURLS"] = "false",
            ["ALLOWEDHOSTS"] = "*",
            ["ASPNETCORE_ALLOWEDHOSTS"] = "*",
            ["ConnectionStrings__App"] = new NpgsqlConnectionStringBuilder(TestDatabase.App) { Port = 1, Timeout = 2 }.ConnectionString,
        }) start.Environment[name] = value;

        var printed = new StringBuilder();
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, line) => { lock (printed) printed.AppendLine(line.Data); };
        process.ErrorDataReceived += (_, line) => { lock (printed) printed.AppendLine(line.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        string Text() { lock (printed) return printed.ToString(); }
        try
        {
            for (var tries = 0; !Text().Contains("Application started"); tries++)
            {
                Assert.True(tries < 300 && !process.HasExited, Text());
                await Task.Delay(100, Cancel);
            }

            // What the computer says, not only what the program does
            var listening = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners().Where(point => ports.Contains(point.Port)).Select(point => $"{point}");
            Assert.Equal([$"127.0.0.1:{ports[0]}"], listening);
            Assert.Equal([$"http://127.0.0.1:{ports[0]}"],
                ListeningOn.Matches(Text()).Select(match => match.Groups[1].Value));

            using var client = new HttpClient { BaseAddress = new($"http://127.0.0.1:{ports[0]}") };
            using var styles = await client.GetAsync("/staff.css", Cancel);
            Assert.Equal(HttpStatusCode.OK, styles.StatusCode);
            // A website can point its own name at this computer, and so read the page
            foreach (var (host, answer) in new[]
            {
                ("127.0.0.1", HttpStatusCode.OK), ("localhost", HttpStatusCode.OK),
                ("planted.example", HttpStatusCode.BadRequest), ("127.0.0.1.planted.example", HttpStatusCode.BadRequest),
            })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "/sign-in") { Headers = { Host = $"{host}:{ports[0]}" } };
                using var named = await client.SendAsync(request, Cancel);
                Assert.True(answer == named.StatusCode, $"{host} gave {named.StatusCode}");
            }
            var (status, page) = await SignIn(client, "planted-name", Password);
            Assert.Equal(HttpStatusCode.InternalServerError, status);
            AssertErrorPage(page);
            Assert.DoesNotContain("planted", Text());
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    // Notes each query, and each account read from the database
    private sealed class Reads : DbCommandInterceptor, IMaterializationInterceptor
    {
        public ConcurrentQueue<string> Queries { get; } = new();
        public ConcurrentQueue<string> Accounts { get; } = new();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData data, InterceptionResult<DbDataReader> result, CancellationToken cancel = default)
        {
            Queries.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public object InitializedInstance(MaterializationInterceptionData data, object entity)
        {
            if (entity is IdentityUser account) Accounts.Enqueue(account.UserName!);
            return entity;
        }
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex Token { get; }

    [GeneratedRegex(@"Now listening on: (\S+)")]
    private static partial Regex ListeningOn { get; }

    [GeneratedRegex(@"\$webArguments = '([^']+)'")]
    private static partial Regex LocalWebArguments { get; }

    private static WebApplicationFactory<Program> App() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:App", TestDatabase.App));

    // Over https, as the sign-in cookies are only sent back there
    private static HttpClient SecureClient(WebApplicationFactory<Program> app, bool followRedirects = true) =>
        app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = followRedirects });

    private static async Task<IdentityUser> AddMei(string password = Password)
    {
        await using var db = Open(TestDatabase.Migrations);
        var mei = new IdentityUser("mei") { NormalizedUserName = "MEI", TwoFactorEnabled = true };
        mei.PasswordHash = Passwords.Hasher.HashPassword(mei, password);
        db.Users.Add(mei);
        await db.SaveChangesAsync(Cancel);
        return mei;
    }

    // As a browser does it: open the page, fill in its form and send that
    private static async Task<Dictionary<string, string>> Form(HttpClient client, string username, string password)
    {
        var page = await client.GetStringAsync("/sign-in", Cancel);
        return new()
        {
            ["__RequestVerificationToken"] = Assert.Single(Token.Matches(page)).Groups[1].Value,
            ["username"] = username,
            ["password"] = password,
        };
    }

    // A form already in one piece. Browsers don't name a character set, and .NET
    // would use one if given.
    private static ByteArrayContent AsForm(string body) => new(Encoding.Latin1.GetBytes(body))
    {
        Headers = { ContentType = new("application/x-www-form-urlencoded") },
    };

    // The page comes back without its token, which is new each time
    private static async Task<(HttpStatusCode Status, string Page)> SignIn(
        HttpClient client, string username, string password, string query = "")
    {
        var fields = await Form(client, username, password);
        using var response = await client.PostAsync($"/sign-in{query}", new FormUrlEncodedContent(fields), Cancel);
        return (response.StatusCode, Token.Replace(await response.Content.ReadAsStringAsync(Cancel), ""));
    }

    private static async Task<string> AssertFailsPlainly(
        string environment, string connection, string username, string password)
    {
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
            .UseEnvironment(environment)
            .UseSetting("ConnectionStrings:App", connection));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("Accept", "text/html");

        var (status, page) = await SignIn(client, username, password);

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        AssertErrorPage(page);
        return page;
    }

    private static void AssertErrorPage(string page)
    {
        Assert.Contains("That didn't work.", WebUtility.HtmlDecode(page));
        foreach (var detail in new[]
        {
            "planted", "mei", "caf", "Exception", "Npgsql", "Postgres", "security_log", "RoseAndSteam", "   at ",
            "Antiforgery", "Cookie", "staff_app",
        })
        {
            Assert.DoesNotContain(detail, page, StringComparison.OrdinalIgnoreCase);
        }
        // The names of code files, but not staff.css
        Assert.DoesNotMatch(@"\.cs(html)?\b", page);
    }

    private static void AssertHeaders(HttpResponseMessage response)
    {
        string Header(string name) => string.Join(", ", response.Headers.TryGetValues(name, out var values) ? values : []);
        var policy = Header("Content-Security-Policy");
        foreach (var rule in new[] { "default-src 'none'", "base-uri 'none'", "form-action 'self'", "frame-ancestors 'none'" })
        {
            Assert.Contains(rule, policy);
        }
        Assert.DoesNotContain("unsafe", policy);
        Assert.Equal("DENY", Header("X-Frame-Options"));
        Assert.Equal("nosniff", Header("X-Content-Type-Options"));
        Assert.Equal("same-origin", Header("Referrer-Policy"));
        Assert.Equal("noindex, nofollow", Header("X-Robots-Tag"));
        Assert.Equal("max-age=31536000", Header("Strict-Transport-Security"));
        Assert.Equal("same-origin", Header("Cross-Origin-Opener-Policy"));
        Assert.Equal("same-origin", Header("Cross-Origin-Resource-Policy"));
        Assert.Equal("camera=(), microphone=(), geolocation=(), payment=(), usb=()", Header("Permissions-Policy"));
        Assert.Contains("no-store", Header("Cache-Control"));
    }

    // With its table out of reach, nothing can be written to the log
    private static async Task Hide(Func<Task> action)
    {
        await Execute(TestDatabase.Admin, "ALTER TABLE security_log RENAME TO hidden");
        try { await action(); }
        finally { await Execute(TestDatabase.Admin, "ALTER TABLE hidden RENAME TO security_log"); }
    }

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static Task<string[]> Log() => Rows("event, result, db_user, account_id, account_name", "security_log");
}
