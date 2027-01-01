using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// SEC-1 and SEC-3: waits, paused codes and the bot check. The rest of CodeTests, whose
// helpers it uses. The figures are from the sign-in waits in the plan.
public partial class CodeTests
{
    private const string WrongPassword = "The username or password is wrong.";
    private const string BotScript = "https://challenges.cloudflare.com/turnstile/v0/api.js";
    private const string AskForCheck = "Complete the check below";
    private const string Bad = "planted wrong password";
    // Kept for documentation, so nobody's
    private const string Home = "203.0.113.7";

    [Fact]
    public async Task EachRoundAllowsFewerTriesAndWaitsLonger()
    {
        await AddStaff("mei");
        var clock = new Clock();
        await using var app = StartAt(clock);
        var visitor = From(app, Home);
        var rounds = new (int Tries, TimeSpan Wait)[]
        {
            (5, TimeSpan.FromMinutes(1)), (4, TimeSpan.FromMinutes(5)), (3, TimeSpan.FromMinutes(15)),
            (2, TimeSpan.FromHours(1)), (1, TimeSpan.FromHours(12)), (1, TimeSpan.FromHours(24)), (1, TimeSpan.FromHours(24)),
        };
        foreach (var (tries, wait) in rounds)
        {
            for (var i = 0; i < tries; i++)
            {
                // One below the limit, a right password still works
                Assert.True(await PasswordWorks(visitor), $"Refused before try {i + 1} of {tries}");
                Assert.Contains(WrongPassword, (await visitor.SignIn("mei", Bad, Good)).Page);
            }
            Assert.False(await PasswordWorks(visitor), $"No wait after {tries} tries");
            clock.Move(wait - TimeSpan.FromSeconds(1));
            Assert.False(await PasswordWorks(visitor), $"The wait was under {wait}");
            clock.Move(TimeSpan.FromSeconds(1));
        }
        Assert.True(await PasswordWorks(visitor));
        Assert.Equal(7, (await Log()).Count(line => line.StartsWith("address_wait_started succeeded")));
        Assert.Equal(17, (await Log()).Count(line => line.StartsWith("password_checked failed")));
    }

    // Or a flood of tries would keep a shared connection waiting for ever, and fill the log
    [Fact]
    public async Task TriesDuringAWaitAreNotCheckedCountedOrLogged()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = StartAt(clock);
        var visitor = From(app, Home);
        var atCode = await PastPasswordFrom(app, Home);
        await WrongTry(visitor, 5);
        var (log, counts) = (await Log(), await Counts());

        for (var i = 0; i < 5; i++)
        {
            await WrongTry(visitor, 1);
            await WrongTry(visitor, 1, "planted-unknown");
            AssertSession(false, atCode, await atCode.Code("planted"));
            AssertSession(false, atCode, await atCode.Code(clock.Code(mei)));
            AssertSession(false, atCode, await atCode.Recovery(mei.Codes[0]));
        }

        Assert.Equal(log, await Log());
        Assert.Equal(counts, await Counts());
        clock.Move(TimeSpan.FromMinutes(1));
        AssertSession(true, atCode, await atCode.Recovery(mei.Codes[0]));
    }

    [Fact]
    public async Task PasswordsCodesAndRecoveryCodesCountTogether()
    {
        var mei = await AddStaff("mei");
        await using var app = StartAt();
        var visitor = From(app, Home);
        await WrongTry(visitor, 2);
        var atCode = await PastPasswordFrom(app, Home);
        AssertSession(false, atCode, await atCode.Code("planted"));
        AssertSession(false, atCode, await atCode.Recovery("planted"));
        // A right password alone clears nothing
        Assert.True(await PasswordWorks(visitor));
        AssertSession(false, atCode, await atCode.Code("planted"));

        AssertSession(false, atCode, await atCode.Recovery(mei.Codes[0]));
        Assert.False(await PasswordWorks(visitor));
        Assert.Equal($"address_wait_started succeeded staff_app {mei.Account.Id} mei", (await Log())[^1]);
    }

    [Theory]
    [InlineData("code")]
    [InlineData("recovery-code")]
    public async Task AFullSignInClearsTheAddress(string kind)
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = StartAt(clock);
        var visitor = From(app, Home);
        for (var round = 0; round < 2; round++)
        {
            await WrongTry(visitor, 4);
            var atCode = await PastPasswordFrom(app, Home);
            // The fifth try, so counting it first starts a wait that must go with it
            AssertSession(true, atCode, kind == "code" ? await atCode.Code(clock.Code(mei)) : await atCode.Recovery(mei.Codes[round]));
            Assert.DoesNotContain(await Counts(), row => row.StartsWith("address:"));
            clock.Move(TimeSpan.FromSeconds(30));
        }
        Assert.DoesNotContain(await Log(), line => line.StartsWith("address_wait_started"));
    }

    [Fact]
    public async Task ACountIsForgotten48HoursAfterTheLastWrongTry()
    {
        await AddStaff("mei");
        var clock = new Clock();
        await using var app = StartAt(clock);
        var (kept, forgotten) = (From(app, Home), From(app, "198.51.100.1"));
        await WrongTry(kept, 4);
        await WrongTry(forgotten, 4);

        clock.Move(TimeSpan.FromHours(48) - TimeSpan.FromSeconds(1));
        // Works, so it mustn't make the count last longer
        Assert.True(await PasswordWorks(forgotten));
        await WrongTry(kept, 1);
        Assert.False(await PasswordWorks(kept));

        clock.Move(TimeSpan.FromSeconds(1));
        await WrongTry(forgotten, 4);
        Assert.True(await PasswordWorks(forgotten));
        await WrongTry(forgotten, 1);
        Assert.False(await PasswordWorks(forgotten));
    }

    [Fact]
    public async Task OldCountsAreRemovedAtTheNextTryAndByCleanLogs()
    {
        await AddStaff("mei");
        var clock = new Clock();
        await using var app = StartAt(clock);
        await WrongTry(From(app, Home), 1, "planted-old");
        clock.Move(TimeSpan.FromHours(48));
        await WrongTry(From(app, "198.51.100.1"), 1);
        Assert.Equal(2, (await Counts()).Length);

        // The command uses the database's own clock
        await ForgetTries();
        await Execute(TestDatabase.Admin, """
            INSERT INTO sign_in_tries (who, batch, tries, last_at) VALUES
            ('old', gen_random_uuid(), 1, now() - interval '48 hours 1 second'), ('new', gen_random_uuid(), 1, now() - interval '47 hours 59 minutes')
            """);
        var (exitCode, output) = await TestDatabase.Command(TestDatabase.Cleanup, "clean-logs");
        Assert.True(exitCode == 0, output);
        Assert.StartsWith("new", Assert.Single(await Counts()));
    }

    [Fact]
    public async Task ManyTriesAtOnceFromOneAddressGetNoMoreThanTheirFive()
    {
        await AddStaff("mei");
        await using var app = StartAt();
        var visitor = From(app, Home);
        await WrongTry(visitor, 1);
        var ready = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => visitor.ReadyPassword("mei", Bad, Good)));

        var replies = await AllAtOnce(ready);

        Assert.All(replies, reply => Assert.Contains(WrongPassword, reply.Page));
        Assert.Equal(5, (await Log()).Count(line => line.StartsWith("password_checked failed")));
        Assert.Single(await Log(), line => line.StartsWith("address_wait_started"));
        Assert.False(await PasswordWorks(visitor));
    }

    // Counting it first starts a wait, which must go and never be logged
    [Fact]
    public async Task ARightPasswordOnTheLastTryLeavesNoWait()
    {
        await AddStaff("mei");
        await using var app = StartAt();
        var visitor = From(app, Home);
        await WrongTry(visitor, 4);
        var before = await Counts();

        for (var i = 0; i < 3; i++) Assert.True(await PasswordWorks(visitor));

        Assert.Equal(before, await Counts());
        Assert.DoesNotContain(await Log(), line => line.StartsWith("address_wait_started"));
        await WrongTry(visitor, 1);
        Assert.False(await PasswordWorks(visitor));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARightPasswordTakesBackOnlyItsOwnCount(bool rightFirst)
    {
        await AddStaff("mei");
        await using var app = StartAt();
        var visitor = From(app, Home);
        await WrongTry(visitor, 3);
        var right = await visitor.ReadyPassword("mei", Password, Good);
        var wrong = await visitor.ReadyPassword("mei", Bad, Good);

        var replies = await AllAtOnce(rightFirst ? [right, wrong] : [wrong, right]);

        Assert.Single(replies, reply => reply.Location == "/sign-in/code");
        // Four wrong ones now. Counting the right one made five, and that wait must go.
        Assert.True(await PasswordWorks(visitor));
        await WrongTry(visitor, 1);
        Assert.False(await PasswordWorks(visitor));
    }

    // The same on the class itself, where the order is certain
    [Fact]
    public async Task ATryTakenBackNeverComesOffALaterCountOrAnothersTry()
    {
        await using var db = Open(TestDatabase.App);
        var tries = new SignInTries(db, new Clock(), new(TwoFactorKey.ForThisRun));
        var who = tries.Address(Home);

        for (var i = 0; i < 3; i++) await tries.Take(who);
        var right = await tries.Take(who);
        var last = await tries.Take(who);
        Assert.True(last.StartedWait);
        await tries.GiveBack(right);
        // Four wrong tries were made, so the wait for five goes
        Assert.Equal(4, await Tries());
        Assert.True((await tries.Take(who)).StartedWait);
        Assert.False((await tries.Take(who)).Allowed);

        await tries.Clear(who);
        await tries.Take(who);
        await tries.GiveBack(last);
        Assert.Equal(1, await Tries());

        static Task<int> Tries() => TestDatabase.Scalar<int>(TestDatabase.Admin, "SELECT tries FROM sign_in_tries");
    }

    // The owner's rule: nobody who only knows a username may lock its owner out
    [Fact]
    public async Task AnAttackFromOtherAddressesDoesNotStopTheOwner()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = StartAt(clock);
        for (var i = 1; i <= 12; i++) await WrongTry(From(app, $"198.51.100.{i}"), 2);
        await WrongTry(From(app, "192.0.2.1"), 6);

        var owner = await PastPasswordFrom(app, Home);
        AssertSession(true, owner, await owner.Code(clock.Code(mei)));
        Assert.Contains(StaffArea, (await owner.Get("/")).Page);
    }

    // On a real port, with the setting that local.ps1 gives
    [Fact]
    public async Task AFakedAddressHeaderDoesNotGetRoundTheWait()
    {
        await AddStaff("mei");
        await using var app = Start().WithWebHostBuilder(UseFake(new()));
        app.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        app.StartServer();
        Visitor Faking(int i)
        {
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = app.ClientOptions.BaseAddress };
            foreach (var name in new[] { "X-Forwarded-For", "CF-Connecting-IP", "True-Client-IP", "X-Real-IP", "X-Client-IP" })
            {
                client.DefaultRequestHeaders.Add(name, $"198.51.100.{i}");
            }
            client.DefaultRequestHeaders.Add("Forwarded", $"for=198.51.100.{i}");
            return new(client);
        }

        for (var i = 1; i <= 5; i++) await WrongTry(Faking(i), 1);

        Assert.False(await PasswordWorks(Faking(6)));
        Assert.Single(await Log(), line => line.StartsWith("address_wait_started"));
    }

    [Fact]
    public async Task BehindAProxyEachVisitorHasTheirOwnWait()
    {
        await AddStaff("mei");
        using var output = new Output();
        await using var app = StartAt(output: output, header: "CF-Connecting-IP");
        // Everyone's connection comes from the proxy
        Visitor Through(string? address) => From(app, "10.0.0.1", ("CF-Connecting-IP", address));

        await WrongTry(Through(Home), 5);

        Assert.False(await PasswordWorks(Through(Home)));
        Assert.True(await PasswordWorks(Through("198.51.100.1")));
        foreach (var visitor in new[] { Through(null), Through("planted") })
        {
            var reply = await visitor.SignIn("mei", Password, Good);
            Assert.Equal(HttpStatusCode.InternalServerError, reply.Status);
            Assert.DoesNotContain("planted", reply.Page);
        }
        Assert.DoesNotContain("planted", output.Text);
    }

    [Fact]
    public async Task AfterTenWrongCodesFromAnywhereEachOnePausesCodesForLonger()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = StartAt(clock);
        for (var i = 0; i < 9; i++) await WrongCode(app);
        Assert.DoesNotContain(await Log(), line => line.StartsWith("codes_paused"));

        foreach (var pause in new[]
        {
            TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1),
            TimeSpan.FromHours(12), TimeSpan.FromHours(24), TimeSpan.FromHours(24),
        })
        {
            var log = (await Log()).Count(line => line.StartsWith("codes_paused"));
            await WrongCode(app);
            Assert.Equal(log + 1, (await Log()).Count(line => line == $"codes_paused succeeded staff_app {mei.Account.Id} mei"));
            Assert.False(await CodeWorks());
            clock.Move(pause - TimeSpan.FromSeconds(1));
            Assert.False(await CodeWorks());
            clock.Move(TimeSpan.FromSeconds(1));
        }
        Assert.Equal(16, (await Log()).Count(line => line.StartsWith("code_checked failed")));
        Assert.True(await CodeWorks());

        async Task<bool> CodeWorks()
        {
            var visitor = await PastPasswordFrom(app, NextAddress());
            var reply = await visitor.Code(clock.Code(mei));
            if (reply.Location != "/") AssertSession(false, visitor, reply);
            return reply.Location == "/";
        }
    }

    [Fact]
    public async Task WithCodesPausedARecoveryCodeStillWorksAndEndsNoPause()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = StartAt(clock);
        for (var i = 0; i < 10; i++) await WrongCode(app);

        var owner = await PastPasswordFrom(app, Home);
        // Trying the paused codes first mustn't use up the owner's own tries
        var log = await Log();
        for (var i = 0; i < 6; i++) AssertSession(false, owner, await owner.Code(clock.Code(mei)));
        Assert.Equal(log, await Log());
        AssertSession(true, owner, await owner.Recovery(mei.Codes[0]));

        var again = await PastPasswordFrom(app, Home);
        AssertSession(false, again, await again.Code(clock.Code(mei)));
    }

    [Fact]
    public async Task ARightCodeClearsTheWrongOnes()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = StartAt(clock);
        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < 9; i++) await WrongCode(app);
            var owner = await PastPasswordFrom(app, Home);
            // The tenth, so counting it first starts a pause that must go with it
            AssertSession(true, owner, await owner.Code(clock.Code(mei)));
            clock.Move(TimeSpan.FromSeconds(30));
        }
        Assert.DoesNotContain(await Log(), line => line.StartsWith("codes_paused"));
    }

    [Theory]
    [InlineData("reset-password", true, "mei", "planted second password", "planted second password")]
    [InlineData("reset-2fa", false, "mei")]
    [InlineData("remove-staff", true, "mei", "mei")]
    public async Task APasswordResetClearsPausedCodes(string command, bool clears, params string[] answers)
    {
        var (mei, lin) = (await AddStaff("mei"), await AddStaff("lin"));
        await using var app = StartAt();
        for (var i = 0; i < 10; i++) await WrongCode(app);
        await WrongCode(app, "lin");

        await Command(command, answers);

        var left = (await Counts()).Where(row => row.StartsWith("codes:")).ToArray();
        Assert.Equal(!clears, left.Any(row => row.StartsWith($"codes:{mei.Account.Id} ")));
        // Nobody else's
        Assert.Contains(left, row => row.StartsWith($"codes:{lin.Account.Id} "));
    }

    [Fact]
    public async Task ManyCodesAtOnceFromManyAddressesGetNoMoreThanTheirTen()
    {
        await AddStaff("mei");
        await using var app = StartAt();
        for (var i = 0; i < 8; i++) await WrongCode(app);
        var ready = new List<(Visitor, Dictionary<string, string>)>();
        for (var i = 0; i < 12; i++) ready.Add(await (await PastPasswordFrom(app, NextAddress())).Ready("code", "planted"));

        await AllAtOnce([.. ready]);

        Assert.Equal(10, (await Log()).Count(line => line.StartsWith("code_checked failed")));
        Assert.Single(await Log(), line => line.StartsWith("codes_paused"));
    }

    // The entry is undone with everything else, but the count mustn't be
    [Fact]
    public async Task WithTheLogDownWrongTriesStillCount()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = StartAt(clock);
        var visitor = From(app, Home);
        List<Visitor> atCode = [];
        for (var i = 0; i < 11; i++) atCode.Add(await PastPasswordFrom(app, NextAddress()));

        await WithBrokenLog("hidden", async () =>
        {
            for (var i = 0; i < 5; i++)
            {
                Assert.Equal(HttpStatusCode.InternalServerError, (await visitor.SignIn("mei", Bad, Good)).Status);
            }
            foreach (var each in atCode[..10])
            {
                Assert.Equal(HttpStatusCode.InternalServerError, (await each.Code("planted")).Status);
            }
        });

        Assert.False(await PasswordWorks(visitor));
        AssertSession(false, atCode[10], await atCode[10].Code(clock.Code(mei)));
        AssertSession(true, atCode[10], await atCode[10].Recovery(mei.Codes[0]));
    }

    // If only wrong ones counted then, the wait would show which password was right
    [Fact]
    public async Task WithTheLogDownARightPasswordCountsLikeAWrongOne()
    {
        await AddStaff("mei");
        await using var app = StartAt();
        var counts = new List<string>();
        foreach (var password in new[] { Password, Bad })
        {
            await WithBrokenLog("hidden", () => From(app, Home).SignIn("mei", password, Good));
            counts.Add(string.Join('\n', (await Counts()).Select(row => row.Split(' ')[1]).Order()));
            await ForgetTries();
        }
        Assert.Equal(counts[0], counts[1]);
        Assert.Equal("1\n1", counts[0]);
    }

    [Theory]
    [InlineData("mei", "MEI")]
    [InlineData("planted-unknown", "Planted-Unknown")]
    // Names no account can have, such as a password in the wrong box
    [InlineData(Password, Password)]
    [InlineData("", "")]
    [InlineData("mei\ufffe", "mei\ufffe")]
    public async Task TheBotCheckShowsAfterThreeFailuresOnAUsernameFromAnyAddress(string username, string sameAgain)
    {
        await AddStaff("mei");
        await using var app = StartAt();
        var pages = new List<Reply>();
        for (var i = 0; i < 3; i++) pages.Add(await From(app, NextAddress()).SignIn(i == 1 ? sameAgain : username, Bad));

        Assert.All(pages, reply => Assert.Contains(WrongPassword, reply.Page));
        Assert.Equal([false, false, true], pages.Select(reply => reply.Page.Contains(BotScript)));
        Assert.Contains("data-sitekey=\"planted-site\"", pages[2].Page);
        // The next one is asked for the check, whatever the letter case
        var fourth = await From(app, NextAddress()).SignIn(sameAgain, Bad);
        Assert.Contains(AskForCheck, fourth.Page);
        Assert.DoesNotContain(WrongPassword, fourth.Page);
        // Another username is not
        Assert.DoesNotContain(BotScript, (await From(app, NextAddress()).SignIn("lin", Bad)).Page);
    }

    // Were the pages different, or the check gone once its owner signed in, they would
    // show that the account exists
    [Fact]
    public async Task TheBotCheckDoesNotShowWhetherAnAccountExists()
    {
        var mei = await AddStaff("mei");
        await using var app = StartAt();
        var seen = new List<string>();
        foreach (var username in new[] { "mei", "planted-unknown", "planted name no account can have" })
        {
            var pages = new List<string>();
            for (var i = 0; i < 3; i++) pages.Add((await From(app, Home).SignIn(username, Bad)).Page);
            pages.Add((await From(app, Home).SignIn(username, Bad)).Page);
            pages.Add((await From(app, Home).SignIn(username, Bad, "planted-bad-token")).Page);
            seen.Add(string.Join('\n', pages));
            if (username == "mei")
            {
                var owner = await PastPasswordFrom(app, NextAddress());
                AssertSession(true, owner, await owner.Recovery(mei.Codes[0]));
                Assert.Contains(AskForCheck, (await From(app, NextAddress()).SignIn("mei", Bad)).Page);
            }
            // Only the address, as each username has its own count
            await Execute(TestDatabase.Admin, "DELETE FROM sign_in_tries WHERE who LIKE 'address:%'");
        }
        Assert.Single(seen.Distinct());
    }

    [Fact]
    public async Task ManyTriesAtOnceOnOneUsernameCannotSkipTheBotCheck()
    {
        await AddStaff("mei");
        await using var app = StartAt();
        await WrongTry(From(app, NextAddress()), 1);
        var ready = await Task.WhenAll(Enumerable.Range(0, 15).Select(_ => From(app, NextAddress()).ReadyPassword("mei", Bad, null)));

        var replies = await AllAtOnce(ready);

        Assert.Equal(2, replies.Count(reply => reply.Page.Contains(WrongPassword)));
        Assert.Equal(13, replies.Count(reply => reply.Page.Contains(AskForCheck)));
        Assert.Equal(3, (await Log()).Length);
    }

    // It says to do the check, so it is not a wrong try. Nor may it cost a call each time.
    [Fact]
    public async Task ATryWithoutTheCheckIsNotCheckedCountedOrLogged()
    {
        await AddStaff("mei");
        var service = new FakeBotService();
        await using var app = StartAt(service: service);
        for (var i = 0; i < 3; i++) await WrongTry(From(app, NextAddress()), 1);
        var (log, counts) = (await Log(), await Counts());

        for (var i = 0; i < 20; i++)
        {
            var reply = await From(app, Home).SignIn("mei", i % 2 == 0 ? Password : Bad);
            Assert.Contains(AskForCheck, reply.Page);
            Assert.Empty(reply.SetCookies);
        }

        Assert.Equal(log, await Log());
        Assert.Equal(counts, await Counts());
        Assert.Single(service.Sent);
        Assert.Equal("/sign-in/code", (await From(app, Home).SignIn("mei", Password, Good)).Location);
    }

    // Each costs a call and a log entry, so the address's wait must stop them
    [Fact]
    public async Task FailedChecksCountTowardsTheWaitAndStopTheCallsAndEntries()
    {
        var mei = await AddStaff("mei");
        var service = new FakeBotService();
        await using var app = StartAt(service: service);
        for (var i = 0; i < 3; i++) await WrongTry(From(app, NextAddress()), 1);

        for (var i = 0; i < 12; i++)
        {
            var reply = await From(app, Home).SignIn("mei", Password, "planted-bad-token");
            Assert.Equal((HttpStatusCode.OK, null), (reply.Status, reply.Location));
            Assert.Empty(reply.SetCookies);
        }

        // One asked whether it is up
        Assert.Equal(6, service.Sent.Count);
        var log = await Log();
        Assert.Equal(5, log.Count(line => line == $"bot_check failed staff_app {mei.Account.Id} mei"));
        Assert.Equal($"address_wait_started succeeded staff_app {mei.Account.Id} mei", log[^1]);
        // 3 wrong passwords, 5 failed checks and the wait
        Assert.Equal(9, log.Length);
    }

    [Fact]
    public async Task WithTheBotCheckDownTheOwnerStillSignsInAndItIsLoggedOnceAMinute()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        var service = new FakeBotService(_ => FakeBotService.Off);
        await using var app = StartAt(clock, service);
        for (var i = 0; i < 3; i++) await WrongTry(From(app, NextAddress()), 1);

        for (var minute = 1; minute <= 2; minute++)
        {
            for (var i = 0; i < 10; i++) await WrongTry(From(app, NextAddress()), 1, token: null);
            // The browser can't show the check either, so there is no token
            var owner = From(app, Home);
            Assert.Equal("/sign-in/code", (await owner.SignIn("mei", Password)).Location);
            AssertSession(true, owner, await owner.Code(clock.Code(mei)));
            Assert.Equal(minute, service.Sent.Count);
            // Nobody's in particular, as the kept answer is for everyone
            Assert.Equal(minute, (await Log()).Count(line => line == "bot_check unavailable staff_app"));
            clock.Move(TimeSpan.FromMinutes(1));
        }
        // It doesn't open the waits
        await WrongTry(From(app, Home), 5, token: null);
        Assert.False(await PasswordWorks(From(app, Home)));
    }

    [Fact]
    public async Task OnlyAPageThatShowsTheCheckAllowsCloudflare()
    {
        await AddStaff("mei");
        await using var app = StartAt();
        using var client = app.CreateClient();
        async Task<string> Policy(string path)
        {
            using var response = await client.GetAsync(path, Cancel);
            return Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        }
        foreach (var path in new[] { "/sign-in", "/staff.css", "/health" }) Assert.DoesNotContain("cloudflare", await Policy(path));

        for (var i = 0; i < 3; i++) await WrongTry(From(app, NextAddress()), 1);
        var (_, fields) = await From(app, Home).ReadyPassword("mei", Bad, null);
        using var filled = await client.GetAsync("/sign-in", Cancel);
        fields[Visitor.TokenField] = TokenIn(await filled.Content.ReadAsStringAsync(Cancel));
        using var reply = await client.PostAsync("/sign-in", new FormUrlEncodedContent(fields), Cancel);

        Assert.Contains(BotScript, await reply.Content.ReadAsStringAsync(Cancel));
        Assert.Equal("default-src 'none'; style-src 'self'; font-src 'self'; script-src https://challenges.cloudflare.com; "
            + "frame-src https://challenges.cloudflare.com; base-uri 'none'; form-action 'self'; frame-ancestors 'none'",
            Assert.Single(reply.Headers.GetValues("Content-Security-Policy")));

        // The usual one is 300 wide, too wide for a 320 screen with our margins
        Assert.Contains("data-size=\"compact\"", (await From(app, NextAddress()).SignIn("mei", Bad, Good)).Page);
    }

    // SEC-3: wrong, unknown, waiting and right-but-waiting are all alike
    [Fact]
    public async Task AWaitingAddressSeesTheSamePageWhateverItTries()
    {
        await AddStaff("mei");
        await AddStaff("lin", twoFactor: false);
        await using var app = StartAt();
        var visitor = From(app, Home);
        var wrong = await visitor.SignIn("mei", Bad);
        for (var i = 0; i < 4; i++) await WrongTry(visitor, 1, $"planted-{i}");

        foreach (var (username, password) in new[]
        {
            ("mei", Password), ("mei", Bad), ("lin", Password), ("planted-unknown", Password), (Password, ""), ("", ""),
        })
        {
            var reply = await visitor.SignIn(username, password);
            Assert.Equal((wrong.Status, wrong.Page), (reply.Status, reply.Page));
            Assert.Empty(reply.SetCookies);
        }
    }

    // Nearly all the time is the hash, so leaving it out while waiting would show
    [Fact]
    public async Task AWaitingAddressTakesAboutAsLong()
    {
        await AddStaff("mei");
        await using var app = StartAt();
        var (waiting, other) = (From(app, Home), From(app, "198.51.100.1"));
        await WrongTry(waiting, 5);
        await other.SignIn("mei", Bad, Good);

        List<double> held = [], wrong = [], unknown = [];
        for (var i = 0; i < 7; i++)
        {
            held.Add(await Time(waiting, "mei"));
            unknown.Add(await Time(waiting, "planted-unknown"));
            wrong.Add(await Time(other, "mei"));
            await Execute(TestDatabase.Admin, "UPDATE sign_in_tries SET tries = 1 WHERE wait_until IS NULL");
        }

        var usual = wrong.Order().ElementAt(3);
        foreach (var times in new[] { held, unknown })
        {
            var ratio = times.Order().ElementAt(3) / usual;
            Assert.True(ratio is > 0.5 and < 2, $"While waiting it took {ratio:0.00} times as long");
        }

        static async Task<double> Time(Visitor visitor, string username)
        {
            var (ready, fields) = await visitor.ReadyPassword(username, Bad, Good);
            var watch = Stopwatch.StartNew();
            await ready.Post(fields, "/sign-in");
            return watch.Elapsed.TotalMilliseconds;
        }
    }

    // SEC-8, and the owner's rule that what is typed as a username is never stored
    [Fact]
    public async Task NoAddressUsernameTokenOrKeyIsLeftAnywhere()
    {
        const string typed = "planted-typed-as-a-username", token = "planted-bot-token", v6 = "2001:db8:77:88::99";
        var mei = await AddStaff("mei");
        using var output = new Output();
        await using var app = StartAt(output: output);
        var pages = new List<string>();
        async Task Try(string address, string username, string? sent) =>
            pages.Add((await From(app, address).SignIn(username, Bad, sent)).Page);

        // Each way it can go: wrong, asked, failed, waiting, and an error from the database
        for (var i = 0; i < 7; i++) await Try(Home, typed, i == 3 ? null : token);
        for (var i = 0; i < 6; i++) await Try(v6, "mei", token);
        // An address is also a possible username, and the two mustn't match
        await Try("192.0.2.50", Home, null);
        var atCode = await PastPasswordFrom(app, "192.0.2.51");
        for (var i = 0; i < 6; i++) pages.Add((await atCode.Code("planted")).Page);
        var stored = await Counts();
        await Execute(TestDatabase.Admin, "REVOKE UPDATE (tries) ON sign_in_tries FROM staff_app");
        try { await Try("192.0.2.52", typed, token); }
        finally { await Execute(TestDatabase.Admin, "GRANT UPDATE (tries) ON sign_in_tries TO staff_app"); }

        // Shows each output was being read
        Assert.Contains("A request failed: Npgsql.PostgresException 42501", output.Text);
        var postgres = (await TestDatabase.Compose("logs", "--no-color", "postgres")).Output;
        Assert.Contains("permission denied for table sign_in_tries", postgres);
        var rows = await Rows("security_log::text", "security_log");
        Assert.Contains(rows, row => row.Contains("address_wait_started"));

        Assert.All(stored, row => Assert.Matches($"^((address|username):[0-9A-F]{{64}}|codes:{mei.Account.Id}) ", row));
        var hashes = stored.Select(row => row.Split(' ')[0].Split(':')[1]).ToArray();
        Assert.Equal(hashes.Length, hashes.Distinct().Count());
        foreach (var secret in new[]
        {
            typed, typed.ToUpperInvariant(), token, Home, "2001:db8:77:88", "192.0.2.5", "planted-secret", TwoFactorKey.ForThisRun, Bad,
        })
        {
            // Postgres's own output has the test's connections, but none of these addresses
            Assert.All([.. pages, .. rows, .. stored, output.Text, postgres],
                text => Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase));
        }
    }

    // A plain hash of an address can be undone by trying all four billion
    [Fact]
    public async Task WhoIsScrambledWithAKeyAndEachKindHasItsOwn()
    {
        await using var db = Open(TestDatabase.App);
        SignInTries With(string key) => new(db, new Clock(), new(key));
        var (ours, same, other) = (With(TwoFactorKey.ForThisRun), With(TwoFactorKey.ForThisRun), With(Convert.ToBase64String(new byte[32])));

        // The same after a restart
        Assert.Equal(ours.Address(Home), same.Address(Home));
        Assert.NotEqual(ours.Address(Home), other.Address(Home));
        Assert.NotEqual(ours.Username(Home), other.Username(Home));
        Assert.Equal(ours.Username("mei"), ours.Username("MEI"));
        Assert.NotEqual(ours.Username("mei"), ours.Username("mei "));
        Assert.NotEqual(ours.Address(Home).Split(':')[1], ours.Username(Home).Split(':')[1]);
    }

    [Theory]
    [InlineData("Proxy__AddressHeader")]
    [InlineData("Turnstile__SiteKey")]
    [InlineData("Turnstile__SecretKey")]
    public async Task WithoutThisSettingTheWebAppNamesItAndStops(string missing)
    {
        var settings = new Dictionary<string, string>(TestSettings.All) { [TwoFactorKey.Setting] = TwoFactorKey.ForThisRun };
        settings.Remove(missing);

        var (exitCode, output) = await TestDatabase.Web(settings);

        Assert.Equal(1, exitCode);
        Assert.StartsWith(missing, output.Trim());
        Assert.DoesNotContain("listening", output);
        Assert.DoesNotContain(TwoFactorKey.ForThisRun, output);
    }

    private const string Good = FakeBotService.Token;
    private int lastAddress;

    // Never used twice in a test
    private string NextAddress() => $"100.64.{++lastAddress / 250}.{lastAddress % 250 + 1}";

    private static Action<IWebHostBuilder> UseFake(FakeBotService service) => host => host.ConfigureTestServices(services => services
        .AddSingleton(given => new BotCheck("planted-site", "planted-secret", service, given.GetRequiredService<TimeProvider>())));

    // Each request says which address it comes from, as the test server has none
    private static WebApplicationFactory<Program> StartAt(
        Clock? clock = null, FakeBotService? service = null, Output? output = null, string header = "none") =>
        Start(clock, output).WithWebHostBuilder(host =>
        {
            UseFake(service ?? new())(host);
            // As the real app does. Connecting again for each count makes these tests slow.
            host.UseSetting("ConnectionStrings:App", $"{TestDatabase.App};Pooling=true");
            host.UseSetting("Proxy:AddressHeader", header);
            host.ConfigureTestServices(services => services.AddSingleton<IStartupFilter, Addresses>());
        });

    private sealed class Addresses : IStartupFilter
    {
        public const string Header = "Test-Connection";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, rest) =>
            {
                if (context.Request.Headers[Header].ToString() is { Length: > 0 } address)
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(address);
                }
                return rest(context);
            });
            next(app);
        };
    }

    private static Visitor From(WebApplicationFactory<Program> app, string address, params (string Name, string? Value)[] headers)
    {
        var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        client.DefaultRequestHeaders.Add(Addresses.Header, address);
        foreach (var (name, value) in headers)
        {
            if (value is not null) client.DefaultRequestHeaders.Add(name, value);
        }
        return new(client);
    }

    private static async Task<Visitor> PastPasswordFrom(WebApplicationFactory<Program> app, string address, string username = "mei")
    {
        var visitor = From(app, address);
        Assert.Equal("/sign-in/code", (await visitor.SignIn(username, Password, Good)).Location);
        return visitor;
    }

    private static async Task<bool> PasswordWorks(Visitor visitor)
    {
        var reply = await visitor.Copy().SignIn("mei", Password, Good);
        if (reply.Location == "/sign-in/code") return true;
        Assert.Contains(WrongPassword, reply.Page);
        Assert.Empty(reply.SetCookies);
        return false;
    }

    private static async Task WrongTry(Visitor visitor, int times, string username = "mei", string? token = Good)
    {
        for (var i = 0; i < times; i++) Assert.Contains(WrongPassword, (await visitor.SignIn(username, Bad, token)).Page);
    }

    // From an address of its own, so only the account's count grows
    private async Task WrongCode(WebApplicationFactory<Program> app, string username = "mei")
    {
        var visitor = await PastPasswordFrom(app, NextAddress(), username);
        AssertSession(false, visitor, await visitor.Code("planted"));
    }

    // Holds every count until all of them are waiting, then lets go, so they overlap.
    // They then go through in the order they came.
    private static async Task<Reply[]> AllAtOnce((Visitor Visitor, Dictionary<string, string> Fields)[] ready)
    {
        var sent = new List<Task<Reply>>();
        await WhileHolding("SELECT 1 FROM sign_in_tries FOR UPDATE", async () =>
        {
            foreach (var (visitor, fields) in ready)
            {
                sent.Add(visitor.Post(fields, fields.ContainsKey("password") ? "/sign-in" : "/sign-in/code"));
                await UntilWaiting(sent.Count);
            }
        });
        return await Task.WhenAll(sent);
    }

    private static string TokenIn(string page) => AnyToken.Match(page).Groups[1].Value;

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AnyToken { get; }

    private static Task<string[]> Counts() => TestDatabase.Scalar<string[]>(TestDatabase.Admin,
        "SELECT coalesce(array_agg(concat_ws(' ', who, tries, last_at, wait_until) ORDER BY who COLLATE \"C\"), '{}') FROM sign_in_tries");

    private sealed partial class Visitor
    {
        public async Task<Reply> SignIn(string username, string password, string? token)
        {
            var (visitor, fields) = await ReadyPassword(username, password, token);
            var reply = await visitor.Post(fields, "/sign-in");
            foreach (var (name, value) in visitor.Cookies) Cookies[name] = value;
            return reply;
        }

        public async Task<(Visitor Visitor, Dictionary<string, string> Fields)> ReadyPassword(string username, string password, string? token)
        {
            var copy = Copy();
            Dictionary<string, string> fields = new() { [TokenField] = await copy.FormToken("/sign-in"), ["username"] = username, ["password"] = password };
            if (token is not null) fields[BotCheck.Field] = token;
            return (copy, fields);
        }
    }
}
