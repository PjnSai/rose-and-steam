using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using RoseAndSteam.Staff.Data;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// STAFF-2 and STAFF-3: the code page, with a real Postgres and a clock the tests set
public partial class CodeTests : LogDatabase
{
    private const string Password = "planted café password 生日";
    private const string PasswordCookie = "__Host-staff-password";
    private const string SessionCookie = "__Host-staff-session";
    private const string CodePage = "<h1>Enter your code</h1>";
    private const string Wrong = "That code didn't work.";
    // 220,000 rounds, so made once
    private static readonly string PasswordHash = Passwords.Hasher.HashPassword(new(), Password);

    [Fact]
    public async Task APasswordThenACodeOpensTheStaffArea()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = Visit(app);

        var first = await visitor.SignIn("mei", Password);
        Assert.Equal((HttpStatusCode.Redirect, "/sign-in/code"), (first.Status, first.Location));
        AssertSafe(Assert.Single(first.SetCookies), PasswordCookie);
        Assert.DoesNotContain(mei.Account.Id, visitor.Cookies[PasswordCookie]);
        Assert.Contains(CodePage, (await visitor.Get("/sign-in/code")).Page);

        var second = await visitor.Code(clock.Code(mei));
        Assert.Equal((HttpStatusCode.Redirect, "/"), (second.Status, second.Location));
        AssertSafe(Assert.Single(second.SetCookies, cookie => cookie.StartsWith(SessionCookie)), SessionCookie);
        Assert.False(visitor.Cookies.ContainsKey(PasswordCookie));

        Assert.Contains("<h1>Staff area</h1>", (await visitor.Get("/")).Page);
        Assert.Equal(clock.Step, await LastStep());
        Assert.Equal(
            [$"password_checked succeeded staff_app {mei.Account.Id} mei", $"code_checked succeeded staff_app {mei.Account.Id} mei"],
            await Log());
    }

    [Theory]
    [InlineData(-2, false)]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task ACodeOneSlotEitherSideWorks(int away, bool accepted)
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app);

        var reply = await visitor.Code(clock.Code(mei, away));

        AssertSession(accepted, visitor, reply);
        Assert.Equal(accepted ? clock.Step + away : 0, await LastStep());
    }

    // The clock stands still, so only the record of its use can refuse a code
    [Fact]
    public async Task AUsedCodeAndAnyEarlierOneAreRefused()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app);
        var (used, earlier, next) = (clock.Code(mei), clock.Code(mei, -1), clock.Code(mei, 1));

        var first = visitor.Copy();
        AssertSession(true, first, await first.Code(used));
        foreach (var code in new[] { used, earlier, used })
        {
            // A new sign-in, and a copy of the first one's cookie
            foreach (var another in new[] { await PastPassword(app), visitor.Copy() })
            {
                AssertSession(false, another, await another.Code(code));
            }
        }
        AssertSession(true, visitor, await visitor.Code(next));
    }

    // Held at the lock until both requests have arrived, so they always overlap
    [Fact]
    public async Task TheSameCodeSentTwiceAtOnceGivesOneSession()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app);
        for (var time = 0; time < 25; time++)
        {
            await Execute(TestDatabase.Admin, "UPDATE \"AspNetUsers\" SET \"LastCodeStep\" = 0");
            AssertOneSession(await AtOnce(mei,
                await visitor.Ready("code", clock.Code(mei)), await visitor.Ready("code", clock.Code(mei))));
        }
        var log = await Log();
        Assert.Equal(25, log.Count(line => line.StartsWith("code_checked succeeded")));
        Assert.Equal(25, log.Count(line => line.StartsWith("code_checked failed")));
    }

    [Fact]
    public async Task EachRecoveryCodeWorksOnce()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await PastPassword(app);

        for (var i = 0; i < mei.Codes.Length; i++)
        {
            var first = visitor.Copy();
            AssertSession(true, first, await first.Recovery(mei.Codes[i]));
            Assert.Contains("<h1>Staff area</h1>", (await first.Get("/")).Page);
            Assert.Equal(string.Join(';', mei.Codes[(i + 1)..].Select(TwoFactorSecrets.Hash)), await StoredCodes());

            var second = visitor.Copy();
            AssertSession(false, second, await second.Recovery(mei.Codes[i]));
        }

        // None left, and an empty answer must not match an empty list
        foreach (var typed in new[] { "", "-", mei.Codes[0] })
        {
            AssertSession(false, visitor, await visitor.Recovery(typed));
        }
        var log = await Log();
        Assert.Equal(10, log.Count(line => line == $"recovery_code_checked succeeded staff_app {mei.Account.Id} mei"));
        Assert.Equal(13, log.Count(line => line == $"recovery_code_checked failed staff_app {mei.Account.Id} mei"));
    }

    [Fact]
    public async Task TheSameRecoveryCodeSentTwiceAtOnceGivesOneSession()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await PastPassword(app);
        foreach (var code in mei.Codes)
        {
            AssertOneSession(await AtOnce(mei,
                await visitor.Ready("recovery-code", code), await visitor.Ready("recovery-code", code)));
        }
        Assert.Equal("", await StoredCodes());
    }

    // Both change the same list, so without the lock one would put the other's back
    [Fact]
    public async Task TwoRecoveryCodesSentAtOnceBothWorkAndAreBothUsedUp()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await PastPassword(app);
        foreach (var pair in mei.Codes.Chunk(2))
        {
            var replies = await AtOnce(mei,
                await visitor.Ready("recovery-code", pair[0]), await visitor.Ready("recovery-code", pair[1]));
            Assert.All(replies, reply => Assert.Equal("/", reply.Location));
        }
        Assert.Equal("", await StoredCodes());
    }

    [Fact]
    public async Task ACodeCanBeTypedWithDashesOrSpacesAndInEitherCase()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app);
        var ways = new Func<string, string>[]
        {
            code => code,
            code => TwoFactorSecrets.InGroups(code, '-'),
            code => TwoFactorSecrets.InGroups(code, ' ').ToLowerInvariant(),
            code => $" {code[..5]} - {code[5..].ToLowerInvariant()}\t",
            // What a phone may change a dash to
            code => TwoFactorSecrets.InGroups(code, '\u2013'),
        };
        foreach (var (way, code) in ways.Zip(mei.Codes))
        {
            var copy = visitor.Copy();
            AssertSession(true, copy, await copy.Recovery(way(code)));
        }

        // Authenticator apps show a gap in the middle
        AssertSession(true, visitor, await visitor.Code(clock.Code(mei).Insert(3, " ")));
    }

    [Fact]
    public async Task EveryWrongUsedOrMalformedCodeLooksTheSame()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app);
        var (used, usedRecovery) = (clock.Code(mei), mei.Codes[0]);
        await visitor.Copy().Code(used);
        await visitor.Copy().Recovery(usedRecovery);

        // Right but for the kind of digit, so only 0 to 9 may count
        var fullWidth = string.Concat(clock.Code(mei, 1).Select(digit => (char)(digit - '0' + '\uff10')));
        string[] codes = [used, "", "planted", "12345", "1234567", "-12345", "+12345", "1.2345", fullWidth,
            mei.Codes[1], clock.Code(mei, 1) + "0", new string('9', 5000), clock.Code(mei, 2), clock.Code(mei, -2)];
        string[] recoveryCodes = [usedRecovery, "", "planted", mei.Codes[1][..^1], mei.Codes[1] + "2", clock.Code(mei, 1),
            TwoFactorSecrets.Hash(mei.Codes[1]), $"{mei.Codes[1]};{mei.Codes[2]}", new string('2', 5000)];
        var replies = new List<Reply>();
        foreach (var code in codes) replies.Add(await visitor.Code(code));
        foreach (var code in recoveryCodes) replies.Add(await visitor.Recovery(code));

        Assert.All(replies, reply => AssertSession(false, visitor, reply));
        var page = Assert.Single(replies.Select(reply => reply.Page).Distinct());
        Assert.Contains("<title>Error: ", page);
        var log = await Log();
        Assert.Equal(codes.Length, log.Count(line => line == $"code_checked failed staff_app {mei.Account.Id} mei"));
        Assert.Equal(recoveryCodes.Length, log.Count(line => line == $"recovery_code_checked failed staff_app {mei.Account.Id} mei"));
        // None of that used anything up
        AssertSession(true, visitor, await visitor.Recovery(mei.Codes[1]));
    }

    [Fact]
    public async Task ThePasswordCookieOpensOnlyTheCodePage()
    {
        await AddStaff("mei");
        await using var app = Start();
        var visitor = await PastPassword(app);
        // The same cookie passed off as a session, beside the real one and alone
        var both = visitor.With(SessionCookie, visitor.Cookies[PasswordCookie]);
        var renamed = both.Without(PasswordCookie);

        var locked = LockedRoutes(app);
        Assert.Contains("/sign-in/code", locked);
        foreach (var path in locked.Append("/nothing-here"))
        {
            foreach (var each in new[] { visitor, both })
            {
                var reply = await each.Get(path);
                if (path == "/sign-in/code") Assert.Contains(CodePage, reply.Page);
                else AssertSentToSignIn(reply);
            }
            AssertSentToSignIn(await renamed.Get(path));
        }
    }

    // The other way round: a session isn't a password that has just been typed
    [Fact]
    public async Task ASessionDoesNotOpenTheCodePage()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await PastPassword(app);
        AssertSession(true, visitor, await visitor.Recovery(mei.Codes[0]));

        AssertSentToSignIn(await visitor.Get("/sign-in/code"));
        AssertSentToSignIn(await visitor.With(PasswordCookie, visitor.Cookies[SessionCookie]).Get("/sign-in/code"));
    }

    [Fact]
    public async Task WithoutThePasswordStepNoCodeIsChecked()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var (visitor, fields) = await (await PastPassword(app)).Ready("code", clock.Code(mei));

        AssertSentToSignIn(await visitor.Without(PasswordCookie).Post(fields));
        AssertSentToSignIn(await Visit(app).Post(fields));

        Assert.Equal(0, await LastStep());
        Assert.Single(await Log());
    }

    [Fact]
    public async Task ThePasswordCookieLastsTenMinutes()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app);

        clock.Move(TimeSpan.FromSeconds(10 * 60 - 1));
        // Using the page mustn't make it last longer
        var (ready, fields) = await visitor.Ready("recovery-code", mei.Codes[0]);
        // To a second past it, as .NET still takes it in the second it ends
        clock.Move(TimeSpan.FromSeconds(2));

        AssertSentToSignIn(await ready.Get("/sign-in/code"));
        AssertSentToSignIn(await ready.Post(fields));
        Assert.Single(await Log());
    }

    [Fact]
    public async Task AnAlteredPasswordCookieIsRefused()
    {
        await AddStaff("mei");
        await using var app = Start();
        var visitor = await PastPassword(app);
        var cookie = visitor.Cookies[PasswordCookie];
        foreach (var at in new[] { 0, cookie.Length / 2, cookie.Length - 10 })
        {
            var altered = $"{cookie[..at]}{(cookie[at] == 'A' ? 'B' : 'A')}{cookie[(at + 1)..]}";
            AssertSentToSignIn(await visitor.With(PasswordCookie, altered).Get("/sign-in/code"));
        }
        foreach (var made in new[] { "planted", "", cookie[..^20] })
        {
            AssertSentToSignIn(await visitor.With(PasswordCookie, made).Get("/sign-in/code"));
        }
    }

    [Fact]
    public async Task OnePersonsCodesDoNotFinishAnothersSignIn()
    {
        var mei = await AddStaff("mei");
        var lin = await AddStaff("lin");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app, "lin");

        AssertSession(false, visitor, await visitor.Code(clock.Code(mei)));
        AssertSession(false, visitor, await visitor.Recovery(mei.Codes[0]));
        // A form opened by one and sent with the other's cookie
        var (ready, fields) = await visitor.Ready("code", clock.Code(mei));
        var meis = (await PastPassword(app)).Cookies[PasswordCookie];
        Assert.Equal(HttpStatusCode.BadRequest, (await ready.With(PasswordCookie, meis).Post(fields)).Status);

        Assert.Equal(0, await LastStep());
        AssertSession(true, visitor, await visitor.Code(clock.Code(lin)));
        Assert.Equal($"code_checked succeeded staff_app {lin.Account.Id} lin", (await Log())[^1]);
    }

    // With the owner's own commands, between the password and the code
    [Theory]
    [InlineData("reset-password", "mei", "planted second password", "planted second password")]
    [InlineData("reset-2fa", "mei")]
    [InlineData("remove-staff", "mei", "mei")]
    [InlineData("2FA OFF")]
    public async Task AChangeToTheAccountPartWaySendsThePersonBack(string command, params string[] answers)
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app);
        var code = await visitor.Ready("code", clock.Code(mei));
        var recovery = await visitor.Ready("recovery-code", mei.Codes[0]);

        if (command == "2FA OFF")
        {
            await Execute(TestDatabase.Admin, "UPDATE \"AspNetUsers\" SET \"TwoFactorEnabled\" = false");
        }
        else
        {
            var terminal = new Answers(answers);
            Assert.True(await new AccountCommands(terminal, TestDatabase.Accounts, TwoFactorKey.ForThisRun, new FakeBreachService())
                .Run(command) == 0, terminal.Text);
        }
        var before = await Log();

        foreach (var (ready, fields) in new[] { code, recovery })
        {
            var reply = await ready.Post(fields);
            AssertSentToSignIn(reply);
            // The first cookie is no use now, so it goes, and no session comes
            Assert.False(ready.Cookies.ContainsKey(PasswordCookie));
            Assert.False(ready.Cookies.ContainsKey(SessionCookie));
        }
        Assert.Equal(before, await Log());
    }

    [Fact]
    public async Task AnAccountWith2FaOffLooksLikeAnUnknownOne()
    {
        var mei = await AddStaff("mei", twoFactor: false);
        await using var app = Start();

        var off = await Visit(app).SignIn("mei", Password);
        var unknown = await Visit(app).SignIn("planted-unknown", Password);
        var wrong = await Visit(app).SignIn("mei", "planted wrong password");

        Assert.Equal(HttpStatusCode.OK, off.Status);
        Assert.Contains("The username or password is wrong.", off.Page);
        foreach (var reply in new[] { off, unknown, wrong })
        {
            Assert.Equal((off.Status, off.Page), (reply.Status, reply.Page));
            Assert.Empty(reply.SetCookies);
        }
        Assert.Equal(
            [$"password_checked failed staff_app {mei.Account.Id} mei", "password_checked failed staff_app",
                $"password_checked failed staff_app {mei.Account.Id} mei"],
            await Log());
    }

    // Nearly all the time is the hash, so refusing the account before it would show
    [Fact]
    public async Task AnAccountWith2FaOffTakesAboutAsLongAsAnUnknownOne()
    {
        await AddStaff("mei", twoFactor: false);
        await using var app = Start();
        var visitor = Visit(app);
        foreach (var username in new[] { "mei", "lin" }) await visitor.SignIn(username, Password);

        List<double> off = [], unknown = [];
        for (var i = 0; i < 7; i++)
        {
            off.Add(await Time("mei"));
            unknown.Add(await Time("lin"));
        }

        var ratio = off.Order().ElementAt(3) / unknown.Order().ElementAt(3);
        Assert.True(ratio is > 0.5 and < 2, $"With 2FA off it took {ratio:0.00} times as long");

        async Task<double> Time(string username)
        {
            var watch = Stopwatch.StartNew();
            await visitor.SignIn(username, Password);
            return watch.Elapsed.TotalMilliseconds;
        }
    }

    [Fact]
    public async Task ASessionLastsThirtyMinutesHoweverMuchItIsUsed()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app);
        AssertSession(true, visitor, await visitor.Code(clock.Code(mei)));

        foreach (var seconds in new[] { 16 * 60, 13 * 60, 59 })
        {
            clock.Move(TimeSpan.FromSeconds(seconds));
            var open = await visitor.Get("/");
            Assert.Equal(HttpStatusCode.OK, open.Status);
            Assert.Empty(open.SetCookies);
        }
        // To a second past it, as .NET still takes it in the second it ends
        clock.Move(TimeSpan.FromSeconds(2));
        AssertSentToSignIn(await visitor.Get("/"));
    }

    // No entry, no action: once the log works again, the same codes still do
    [Theory]
    [InlineData("hidden")]
    [InlineData("fails while saving")]
    public async Task IfTheLogEntryIsNotSavedTheCodeIsNotUsedUp(string how)
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app);
        var stored = await StoredCodes();

        await WithBrokenLog(how, async () =>
        {
            Reply[] replies =
            [
                await visitor.Code(clock.Code(mei)), await visitor.Code("planted"),
                await visitor.Recovery(mei.Codes[0]), await visitor.Recovery("planted"),
            ];
            // Alike, so a fault can't tell a right code from a wrong one
            foreach (var reply in replies)
            {
                Assert.Equal((HttpStatusCode.InternalServerError, replies[0].Page), (reply.Status, reply.Page));
                Assert.Empty(reply.SetCookies);
            }
        });

        Assert.Equal(0, await LastStep());
        Assert.Equal(stored, await StoredCodes());
        foreach (var kind in new[] { "code", "recovery-code" })
        {
            var (ready, fields) = await visitor.Ready(kind, kind == "code" ? clock.Code(mei) : mei.Codes[0]);
            AssertSession(true, ready, await ready.Post(fields));
        }
    }

    // A fault, not a wrong code. A recovery code doesn't need the key.
    [Theory]
    [InlineData("planted-damage")]
    [InlineData("ANOTHER ACCOUNT'S")]
    public async Task ADamagedStoredKeyOpensNothingAndShowsNothing(string stored)
    {
        var mei = await AddStaff("mei");
        if (stored != "planted-damage") stored = new TwoFactorSecrets(TwoFactorKey.ForThisRun).Encrypt("another", mei.Key);
        await Execute(TestDatabase.Admin, "UPDATE \"AspNetUserTokens\" SET \"Value\" = $1 WHERE \"Name\" = 'AuthenticatorKey'", stored);
        using var output = new Output();
        var clock = new Clock();
        await using var app = Start(clock, output);
        var visitor = await PastPassword(app);

        var reply = await visitor.Code(clock.Code(mei));

        Assert.Equal(HttpStatusCode.InternalServerError, reply.Status);
        Assert.Empty(reply.SetCookies);
        Assert.Contains("A request failed: System.Security.Cryptography.", output.Text);
        foreach (var secret in new[] { stored, mei.Key, "planted" })
        {
            Assert.DoesNotContain(secret, reply.Page);
            Assert.DoesNotContain(secret, output.Text);
        }
        AssertSession(true, visitor, await visitor.Recovery(mei.Codes[0]));
    }

    [Fact]
    public async Task AForgedFormIsRefusedAndNoCodeIsChecked()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app);

        foreach (var token in new string?[] { null, "planted" })
        {
            var (ready, fields) = await visitor.Ready("code", clock.Code(mei));
            fields.Remove(Visitor.TokenField);
            if (token is not null) fields[Visitor.TokenField] = token;
            var reply = await ready.Post(fields);
            Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
            Assert.Empty(reply.SetCookies);
        }
        Assert.Single(await Log());
        Assert.Equal(0, await LastStep());
    }

    // Addresses are kept in histories and logs
    [Fact]
    public async Task ACodeInTheAddressIsIgnored()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var (visitor, fields) = await (await PastPassword(app)).Ready("code", "");
        var tokenOnly = new Dictionary<string, string> { [Visitor.TokenField] = fields[Visitor.TokenField] };

        foreach (var query in new[] { $"?code={clock.Code(mei)}", $"?recovery-code={mei.Codes[0]}" })
        {
            AssertSession(false, visitor, await visitor.Post(fields, "/sign-in/code" + query));
            AssertSession(false, visitor, await visitor.Post(tokenOnly, "/sign-in/code" + query));
        }
    }

    // On a real port, as the test server has no size limit
    [Fact]
    public async Task AFormOver8KbIsRefusedAndNoCodeIsChecked()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        app.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        app.StartServer();
        // Our own, as the one .NET's test library makes for a real port follows redirects
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = app.ClientOptions.BaseAddress };
        var visitor = new Visitor(client);
        await visitor.SignIn("mei", Password);

        foreach (var (size, opens) in new[] { (8193, false), (8192, true) })
        {
            var (ready, fields) = await visitor.Ready("code", clock.Code(mei));
            var length = (await new FormUrlEncodedContent(fields).ReadAsByteArrayAsync(Cancel)).Length;
            fields["more"] = new string('x', size - length - "&more=".Length);

            // In a header too, or the forgery check would refuse the big one first
            var reply = await ready.Post(fields, token: fields[Visitor.TokenField]);

            if (opens) AssertSession(true, ready, reply);
            else Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        }
        Assert.Equal(2, (await Log()).Length);
    }

    // SEC-8, for this step's forms
    [Fact]
    public async Task NoCodeKeyOrCookieIsLeftAnywhere()
    {
        var mei = await AddStaff("mei");
        using var output = new Output();
        var clock = new Clock();
        await using var app = Start(clock, output);
        var visitor = await PastPassword(app);
        var (code, recovery, wrong) = (clock.Code(mei), mei.Codes[0], "planted-wrong-code");
        var stored = (await StoredCodes()).Split(';');
        var encrypted = await TestDatabase.Scalar<string>(
            TestDatabase.Admin, "SELECT \"Value\" FROM \"AspNetUserTokens\" WHERE \"Name\" = 'AuthenticatorKey'");
        var pages = new List<string>();
        var sessions = new List<string>();

        await WithBrokenLog("hidden", TryEach);
        await TryEach();

        // Shows each output was being read, and that Postgres's has caught up
        Assert.Equal(2, sessions.Count);
        Assert.Contains("Security log entry not saved: recovery_code_checked succeeded", output.Text);
        var postgres = (await TestDatabase.Compose("logs", "--no-color", "postgres")).Output;
        Assert.Contains("relation \"public.security_log\" does not exist", postgres);
        var rows = await Rows("security_log::text", "security_log");
        Assert.Equal(7, rows.Length);

        string[] everywhere = [.. pages, .. rows, output.Text, postgres];
        foreach (var secret in (string[])
            [recovery, TwoFactorSecrets.InGroups(recovery, '-'), wrong, mei.Key, encrypted, TwoFactorKey.ForThisRun,
                mei.Account.SecurityStamp!, visitor.Cookies[PasswordCookie], .. sessions, .. stored])
        {
            Assert.All(everywhere, text => Assert.DoesNotContain(secret, text));
        }
        // Not as part of a time or a longer number, which could match by chance
        Assert.All(everywhere, text => Assert.DoesNotMatch($@"(?<![\d.]){code}(?!\d)", text));

        async Task TryEach()
        {
            foreach (var (field, typed) in new[]
            {
                ("code", code), ("code", code), ("code", wrong),
                ("recovery-code", recovery), ("recovery-code", recovery), ("recovery-code", wrong),
            })
            {
                var (copy, fields) = await visitor.Ready(field, typed);
                pages.Add((await copy.Post(fields)).Page);
                if (!copy.Cookies.TryGetValue(SessionCookie, out var session)) continue;
                sessions.Add(session);
                pages.Add((await copy.Get("/")).Page);
            }
        }
    }

    // Why TwoFactorSecrets exists. It must also use the same names.
    [Fact]
    public async Task IdentitysOwnStoreKeepsBothSecretsReadable()
    {
        await using var db = Open(TestDatabase.Migrations);
        using var store = new UserOnlyStore<IdentityUser, StaffDb>(db);
        var mei = new IdentityUser("mei");
        await store.CreateAsync(mei, Cancel);

        await store.SetAuthenticatorKeyAsync(mei, "planted-key", Cancel);
        await store.ReplaceCodesAsync(mei, ["planted-1", "planted-2"], Cancel);
        await store.UpdateAsync(mei, Cancel);

        Assert.Equal(
            [$"{TwoFactorSecrets.Provider} {TwoFactorSecrets.AuthenticatorKey} planted-key",
                $"{TwoFactorSecrets.Provider} {TwoFactorSecrets.RecoveryCodes} planted-1;planted-2"],
            await TestDatabase.Scalar<string[]>(TestDatabase.Admin, """
                SELECT array_agg(concat_ws(' ', "LoginProvider", "Name", "Value") ORDER BY "Name") FROM "AspNetUserTokens"
                """));
    }

    private sealed record Staff(IdentityUser Account, string Key, string[] Codes);

    private static async Task<Staff> AddStaff(string name, bool twoFactor = true)
    {
        var staff = new Staff(
            new(name) { NormalizedUserName = name.ToUpperInvariant(), PasswordHash = PasswordHash, TwoFactorEnabled = twoFactor },
            TwoFactorSecrets.NewKey(), TwoFactorSecrets.NewRecoveryCodes());
        await using var db = Open(TestDatabase.Migrations);
        db.Users.Add(staff.Account);
        foreach (var (token, value) in new[]
        {
            (TwoFactorSecrets.AuthenticatorKey, new TwoFactorSecrets(TwoFactorKey.ForThisRun).Encrypt(staff.Account.Id, staff.Key)),
            (TwoFactorSecrets.RecoveryCodes, string.Join(';', staff.Codes.Select(TwoFactorSecrets.Hash))),
        })
        {
            db.UserTokens.Add(new() { UserId = staff.Account.Id, LoginProvider = TwoFactorSecrets.Provider, Name = token, Value = value });
        }
        await db.SaveChangesAsync(Cancel);
        return staff;
    }

    // Starts at the beginning of a slot, and moves only when told to
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30 * 30);

        public long Step => now.ToUnixTimeSeconds() / 30;
        public override DateTimeOffset GetUtcNow() => now;
        public void Move(TimeSpan by) => now += by;
        public string Code(Staff staff, int away = 0) => AuthenticatorCodes.At(staff.Key, Step + away);
    }

    private sealed class Answers(string[] answers) : ITerminal
    {
        private readonly Queue<string> left = new(answers);

        public string Text { get; private set; } = "";
        public bool IsReal => true;
        public string? Ask(string question) => left.Dequeue();
        public string? AskHidden(string question) => left.Dequeue();
        public void Say(string text) => Text += text;
        public void Complain(string text) => Text += text;
    }

    private static WebApplicationFactory<Program> Start(Clock? clock = null, Output? output = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
            .UseSetting("ConnectionStrings:App", TestDatabase.App)
            .ConfigureLogging(logging => { if (output is not null) logging.AddProvider(output); })
            .ConfigureTestServices(services => services.AddSingleton<TimeProvider>(clock ?? new Clock())));

    private static Visitor Visit(WebApplicationFactory<Program> app) => new(app.CreateClient(
        new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false, HandleCookies = false }));

    private static async Task<Visitor> PastPassword(WebApplicationFactory<Program> app, string username = "mei")
    {
        var visitor = Visit(app);
        Assert.Equal("/sign-in/code", (await visitor.SignIn(username, Password)).Location);
        return visitor;
    }

    // The page is without its tokens, which are new each time
    private sealed record Reply(HttpStatusCode Status, string? Location, string Page, string[] SetCookies);

    // A browser whose cookies can be read, copied and changed
    private sealed partial class Visitor(HttpClient client)
    {
        public const string TokenField = "__RequestVerificationToken";

        public Dictionary<string, string> Cookies { get; private init; } = [];

        public Visitor Copy() => new(client) { Cookies = new(Cookies) };

        public Visitor With(string cookie, string value)
        {
            var copy = Copy();
            copy.Cookies[cookie] = value;
            return copy;
        }

        public Visitor Without(string cookie)
        {
            var copy = Copy();
            copy.Cookies.Remove(cookie);
            return copy;
        }

        public Task<Reply> Get(string path) => Send(new(HttpMethod.Get, path));

        public Task<Reply> Post(Dictionary<string, string> fields, string path = "/sign-in/code", string? token = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(fields) };
            if (token is not null) request.Headers.Add("RequestVerificationToken", token);
            return Send(request);
        }

        public async Task<Reply> SignIn(string username, string password) => await Post(
            new() { [TokenField] = await FormToken("/sign-in"), ["username"] = username, ["password"] = password }, "/sign-in");

        public Task<Reply> Code(string typed) => Fill("code", typed);
        public Task<Reply> Recovery(string typed) => Fill("recovery-code", typed);

        // A copy with the form open and filled in, to send later
        public async Task<(Visitor Visitor, Dictionary<string, string> Fields)> Ready(string field, string typed)
        {
            var copy = Copy();
            return (copy, new() { [TokenField] = await copy.FormToken("/sign-in/code"), [field] = typed });
        }

        private async Task<Reply> Fill(string field, string typed) =>
            await Post(new() { [TokenField] = await FormToken("/sign-in/code"), [field] = typed });

        private async Task<string> FormToken(string path)
        {
            using var response = await Exchange(new(HttpMethod.Get, path));
            var tokens = Token.Matches(await response.Content.ReadAsStringAsync(Cancel));
            Assert.NotEmpty(tokens);
            return tokens[0].Groups[1].Value;
        }

        private async Task<Reply> Send(HttpRequestMessage request)
        {
            using var response = await Exchange(request);
            return new(response.StatusCode, response.Headers.Location?.OriginalString,
                Token.Replace(await response.Content.ReadAsStringAsync(Cancel), ""), SetCookies(response));
        }

        private async Task<HttpResponseMessage> Exchange(HttpRequestMessage request)
        {
            using (request)
            {
                if (Cookies.Count > 0) request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(pair => $"{pair.Key}={pair.Value}")));
                var response = await client.SendAsync(request, Cancel);
                foreach (var cookie in SetCookies(response))
                {
                    var pair = cookie.Split(';')[0].Split('=', 2);
                    // An empty one is .NET taking it away
                    if (pair[1] == "") Cookies.Remove(pair[0]);
                    else Cookies[pair[0]] = pair[1];
                }
                return response;
            }
        }

        private static string[] SetCookies(HttpResponseMessage response) =>
            [.. response.Headers.TryGetValues("Set-Cookie", out var values) ? values : []];

        [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
        private static partial Regex Token { get; }
    }

    // Holds the account until both requests are waiting for it, then lets them go
    private static async Task<Reply[]> AtOnce(Staff staff, params (Visitor Visitor, Dictionary<string, string> Fields)[] ready)
    {
        Task<Reply>[] sent;
        await using (var holder = new NpgsqlConnection(TestDatabase.Admin))
        {
            await holder.OpenAsync(Cancel);
            await using var transaction = await holder.BeginTransactionAsync(Cancel);
            await Execute(holder, "SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\" = $1 FOR UPDATE", staff.Account.Id);
            sent = [.. ready.Select(each => each.Visitor.Post(each.Fields))];
            for (var tries = 0; await Waiting() < ready.Length; tries++)
            {
                Assert.True(tries < 500, "The requests never waited for the account");
                await Task.Delay(10, Cancel);
            }
            await transaction.CommitAsync(Cancel);
        }
        return await Task.WhenAll(sent);

        static Task<long> Waiting() => TestDatabase.Scalar<long>(TestDatabase.Admin,
            "SELECT count(*) FROM pg_stat_activity WHERE usename = 'staff_app' AND wait_event_type = 'Lock'");
    }

    private static void AssertOneSession(Reply[] replies)
    {
        Assert.Equal(2, replies.Length);
        Assert.Single(replies, reply => reply.Location == "/" && reply.SetCookies.Any(cookie => cookie.StartsWith(SessionCookie)));
        Assert.Single(replies, reply => reply.Status == HttpStatusCode.OK && reply.SetCookies.Length == 0);
    }

    private static void AssertSession(bool given, Visitor visitor, Reply reply)
    {
        if (given)
        {
            Assert.Equal((HttpStatusCode.Redirect, "/"), (reply.Status, reply.Location));
            Assert.True(visitor.Cookies.ContainsKey(SessionCookie));
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, reply.Status);
            Assert.Contains(Wrong, WebUtility.HtmlDecode(reply.Page));
            Assert.Empty(reply.SetCookies);
            Assert.False(visitor.Cookies.ContainsKey(SessionCookie));
        }
    }

    private static void AssertSentToSignIn(Reply reply)
    {
        Assert.Equal((HttpStatusCode.Redirect, "/sign-in"), (reply.Status, reply.Location));
        Assert.Empty(reply.Page);
    }

    // With __Host-, a browser refuses it unless it is Secure, for every path, and names no other site
    private static void AssertSafe(string cookie, string name)
    {
        var parts = cookie.Split("; ");
        Assert.StartsWith($"{name}=", parts[0]);
        Assert.Equal(["httponly", "path=/", "samesite=strict", "secure"], parts[1..].Order(StringComparer.Ordinal));
    }

    private static string[] LockedRoutes(WebApplicationFactory<Program> app) =>
        [.. app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(route => route.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Select(route => "/" + route.RoutePattern.RawText?.TrimStart('/'))];

    private static async Task WithBrokenLog(string how, Func<Task> action)
    {
        var (start, end) = how == "hidden"
            ? ("ALTER TABLE security_log RENAME TO hidden", "ALTER TABLE hidden RENAME TO security_log")
            : ("""
                CREATE FUNCTION planted() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'planted'; END $$;
                CREATE CONSTRAINT TRIGGER planted AFTER INSERT ON security_log
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION planted()
                """, "DROP FUNCTION planted() CASCADE");
        await Execute(TestDatabase.Admin, start);
        try { await action(); }
        finally { await Execute(TestDatabase.Admin, end); }
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static Task<long> LastStep() => TestDatabase.Scalar<long>(
        TestDatabase.Admin, "SELECT \"LastCodeStep\" FROM \"AspNetUsers\" WHERE \"UserName\" = 'mei'");

    private static Task<string> StoredCodes() => TestDatabase.Scalar<string>(
        TestDatabase.Admin, "SELECT \"Value\" FROM \"AspNetUserTokens\" WHERE \"Name\" = 'RecoveryCodes'");

    private static Task<string[]> Log() => Rows("event, result, db_user, account_id, account_name", "security_log");
}
