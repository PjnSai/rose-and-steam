using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// R8 and STAFF-3: sessions and sign-out. The rest of CodeTests, whose helpers it uses.
public partial class CodeTests
{
    private const string AntiforgeryCookie = ".AspNetCore.Antiforgery.";
    private const string StaffArea = "<h1>Staff area</h1>";

    // A copied cookie is what a thief would have
    [Fact]
    public async Task SignOutEndsThatSessionOnTheServerAndNoOther()
    {
        var (mei, lin) = (await AddStaff("mei"), await AddStaff("lin"));
        await using var app = Start();
        var (visitor, phone, other) = (await SignedIn(app, mei), await SignedIn(app, mei, 1), await SignedIn(app, lin));
        var stolen = visitor.Copy();
        Assert.Contains(StaffArea, (await stolen.Get("/")).Page);

        var reply = await visitor.SignOut();

        AssertSentToSignIn(reply);
        Assert.False(visitor.Cookies.ContainsKey(SessionCookie));
        AssertSentToSignIn(await stolen.Get("/"));
        Assert.Contains(StaffArea, (await phone.Get("/")).Page);
        Assert.Contains(StaffArea, (await other.Get("/")).Page);
        Assert.Equal($"signed_out succeeded staff_app {mei.Account.Id} mei", (await Log())[^1]);
        Assert.Equal(2, await Sessions());
    }

    [Theory]
    [InlineData("reset-password", "mei", "planted second password", "planted second password")]
    [InlineData("reset-2fa", "mei")]
    [InlineData("remove-staff", "mei", "mei")]
    [InlineData("2FA OFF")]
    public async Task AChangeToTheAccountEndsAllThatPersonsSessions(string command, params string[] answers)
    {
        var (mei, lin) = (await AddStaff("mei"), await AddStaff("lin"));
        await using var app = Start();
        var (laptop, phone, other) = (await SignedIn(app, mei), await SignedIn(app, mei, 1), await SignedIn(app, lin));

        if (command == "2FA OFF")
        {
            await Execute(TestDatabase.Admin, "UPDATE \"AspNetUsers\" SET \"TwoFactorEnabled\" = false WHERE \"UserName\" = 'mei'");
        }
        else
        {
            await Command(command, answers);
            Assert.Equal(1, await Sessions());
        }

        AssertSentToSignIn(await laptop.Get("/"));
        AssertSentToSignIn(await phone.Get("/"));
        Assert.Contains(StaffArea, (await other.Get("/")).Page);
    }

    // If the change can't be saved, neither is the end of the sessions
    [Theory]
    [InlineData("reset-password", "mei", "planted second password", "planted second password")]
    [InlineData("reset-2fa", "mei")]
    [InlineData("remove-staff", "mei", "mei")]
    public async Task AChangeThatIsUndoneEndsNoSession(string command, params string[] answers)
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await SignedIn(app, mei);

        await WithBrokenLog("fails while saving", async () =>
            Assert.Equal(1, await Tool(new Answers(answers)).Run(command)));

        Assert.Contains(StaffArea, (await visitor.Get("/")).Page);
    }

    // Held at the account until both are waiting, so they always overlap, in both orders
    [Theory]
    [InlineData("code", true, "reset-password", "mei", "planted second password", "planted second password")]
    [InlineData("code", false, "reset-password", "mei", "planted second password", "planted second password")]
    [InlineData("recovery-code", true, "reset-2fa", "mei")]
    [InlineData("recovery-code", false, "reset-2fa", "mei")]
    [InlineData("code", true, "reset-2fa", "mei")]
    [InlineData("code", false, "reset-2fa", "mei")]
    [InlineData("recovery-code", true, "remove-staff", "mei", "mei")]
    [InlineData("recovery-code", false, "remove-staff", "mei", "mei")]
    public async Task ASignInAtTheSameMomentAsAChangeLeavesNoSession(
        string kind, bool signInFirst, string command, params string[] answers)
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var (visitor, fields) = await (await PastPassword(app)).Ready(kind, kind == "code" ? clock.Code(mei) : mei.Codes[0]);
        var terminal = new Answers(answers);
        Task<Reply>? signIn = null;
        Task<int>? change = null;

        await WhileHolding("SELECT 1 FROM \"AspNetUsers\" FOR UPDATE", async () =>
        {
            for (var waiting = 1; waiting <= 2; waiting++)
            {
                if (waiting == 1 == signInFirst) signIn = visitor.Post(fields);
                else change = Task.Run(() => Tool(terminal).Run(command), Cancel);
                await UntilWaiting(waiting);
            }
        });

        Assert.True(await change! == 0, terminal.Text);
        var reply = await signIn!;
        // The first to arrive wins, and the change always has the last word
        Assert.Equal((HttpStatusCode.Redirect, signInFirst ? "/" : "/sign-in"), (reply.Status, reply.Location));
        AssertSentToSignIn(await visitor.Get("/"));
        Assert.Equal(0, await Sessions());
    }

    // Or a sign-in would hang until the owner finished typing
    [Theory]
    [InlineData("reset-password", "mei", "planted second password", "planted second password")]
    [InlineData("reset-2fa", "mei")]
    [InlineData("remove-staff", "mei", "mei")]
    public async Task NoCommandHoldsTheAccountWhileItWaits(string command, params string[] answers)
    {
        await AddStaff("mei");
        var waits = 0;
        async Task Free()
        {
            waits++;
            // Fails at once if anything holds it
            await Execute(TestDatabase.Admin, "SELECT 1 FROM \"AspNetUsers\" FOR UPDATE NOWAIT");
        }
        var terminal = new Answers(answers) { BeforeEach = () => Free().GetAwaiter().GetResult() };
        var web = new FakeBreachService(async _ =>
        {
            await Free();
            return new() { Content = new StringContent(FakeBreachService.OtherRows) };
        });

        Assert.True(await Tool(terminal, web).Run(command) == 0, terminal.Text);

        Assert.Equal(answers.Length + (command == "reset-password" ? 1 : 0), waits);
    }

    // The request is already waiting for the session's row when the session ends
    [Fact]
    public async Task ARequestWaitingWhileTheSessionEndsIsRefused()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await SignedIn(app, mei);
        Task<Reply>? request = null;

        await WhileHolding("DELETE FROM staff_sessions", async () =>
        {
            request = visitor.Get("/");
            await UntilWaiting(1);
        });

        AssertSentToSignIn(await request!);
        Assert.Equal(0, await Sessions());
    }

    [Fact]
    public async Task SignOutAtTheSameMomentAsAnotherRequestStillEndsTheSession()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        for (var time = 0; time < 5; time++)
        {
            var visitor = await SignedIn(app, mei, time);
            var forms = new[] { await visitor.SignOutForm(), await visitor.SignOutForm() };
            Task<Reply>[] signOuts = [];
            Task<Reply>? page = null;

            await WhileHolding("SELECT 1 FROM staff_sessions FOR UPDATE", async () =>
            {
                signOuts = [.. forms.Select(form => form.Visitor.Post(form.Fields, "/sign-out"))];
                page = visitor.Copy().Get("/");
                await UntilWaiting(3);
            });

            foreach (var reply in await Task.WhenAll(signOuts)) AssertSentToSignIn(reply);
            await page!;
            AssertSentToSignIn(await visitor.Get("/"));
            Assert.Equal(0, await Sessions());
            // Ended once, so logged once
            Assert.Equal(time + 1, (await Log()).Count(line => line.StartsWith("signed_out")));
        }
    }

    [Fact]
    public async Task ASessionEndsAfterThirtyMinutesWithoutUse()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await SignedIn(app, mei);

        // Each use starts the 30 minutes again
        foreach (var _ in new int[3])
        {
            clock.Move(TimeSpan.FromSeconds(30 * 60 - 1));
            var open = await visitor.Get("/");
            Assert.Contains(StaffArea, open.Page);
            Assert.Empty(open.SetCookies);
        }
        clock.Move(TimeSpan.FromMinutes(30));
        AssertSentToSignIn(await visitor.Get("/"));
        // Being refused isn't use
        AssertSentToSignIn(await visitor.Get("/"));
    }

    // .NET still takes the cookie in the second it ends, so at exactly 8 hours only the
    // server's own rule can refuse it
    [Fact]
    public async Task ASessionEndsAfterEightHoursHoweverMuchItIsUsed()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await SignedIn(app, mei);

        for (var minutes = 20; minutes < 8 * 60; minutes += 20)
        {
            clock.Move(TimeSpan.FromMinutes(20));
            Assert.Contains(StaffArea, (await visitor.Get("/")).Page);
        }
        clock.Move(TimeSpan.FromSeconds(20 * 60 - 1));
        Assert.Contains(StaffArea, (await visitor.Get("/")).Page);
        clock.Move(TimeSpan.FromSeconds(1));
        AssertSentToSignIn(await visitor.Get("/"));
    }

    // With the server's record made fresh again, only the cookie's own limit is left
    [Fact]
    public async Task TheCookieItselfAlsoEndsAfterEightHours()
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await SignedIn(app, mei);

        foreach (var (seconds, opens) in new[] { (8 * 60 * 60 - 1, true), (2, false) })
        {
            clock.Move(TimeSpan.FromSeconds(seconds));
            await Execute(TestDatabase.Admin, "UPDATE staff_sessions SET started_at = $1, last_used_at = $1", clock.GetUtcNow());
            var reply = await visitor.Get("/");
            if (opens) Assert.Contains(StaffArea, reply.Page);
            else AssertSentToSignIn(reply);
        }
    }

    // The app's clock is ten days from Postgres's, so mixing the two would show
    [Theory]
    [InlineData(-10)]
    [InlineData(10)]
    public async Task EveryTimeIsFromTheAppsClock(int days)
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        clock.Move(TimeSpan.FromDays(days));
        await using var app = Start(clock);
        var visitor = await SignedIn(app, mei);
        var started = clock.GetUtcNow();

        clock.Move(TimeSpan.FromMinutes(29));
        Assert.Contains(StaffArea, (await visitor.Get("/")).Page);

        foreach (var (column, time) in new[] { ("started_at", started), ("last_used_at", clock.GetUtcNow()) })
        {
            Assert.Equal(time.UtcDateTime, await TestDatabase.Scalar<DateTime>(TestDatabase.Admin, $"SELECT {column} FROM staff_sessions"));
        }
    }

    // A session that was planted or copied before must be no use afterwards
    [Fact]
    public async Task SigningInAgainMakesANewSessionAndEndsThatBrowsersOldOne()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var (visitor, phone) = (await SignedIn(app, mei), await SignedIn(app, mei, 1));
        var old = visitor.Copy();

        Assert.Equal("/sign-in/code", (await visitor.SignIn("mei", Password)).Location);
        Assert.Contains(StaffArea, (await old.Get("/")).Page);
        AssertSession(true, visitor, await visitor.Recovery(mei.Codes[2]));

        Assert.NotEqual(TokenOf(app, old), TokenOf(app, visitor));
        Assert.Contains(StaffArea, (await visitor.Get("/")).Page);
        AssertSentToSignIn(await old.Get("/"));
        Assert.Contains(StaffArea, (await phone.Get("/")).Page);
    }

    [Fact]
    public async Task APersonsExpiredSessionsAreRemovedAtTheirNextSignIn()
    {
        var (mei, lin) = (await AddStaff("mei"), await AddStaff("lin"));
        var clock = new Clock();
        await using var app = Start(clock);
        await SignedIn(app, mei);
        await SignedIn(app, lin);
        clock.Move(TimeSpan.FromMinutes(29));
        var kept = await SignedIn(app, mei, 1);
        Assert.Equal(3, await Sessions());

        clock.Move(TimeSpan.FromMinutes(1));
        await SignedIn(app, mei, 2);

        // Mei's second and third, and Lin's, which waits for Lin
        Assert.Equal(3, await Sessions());
        Assert.Contains(StaffArea, (await kept.Get("/")).Page);
    }

    // Only routes marked as open skip the check. A name with no route at all must not.
    [Fact]
    public async Task AGenuineCookieWithoutItsRowOpensNothing()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await SignedIn(app, mei);
        string[] unknown = ["/nothing-here", "/sign-in/nothing-here", "/health/nothing-here", "/wwwroot/staff.css"];
        // With its row it is let in, and told there is no such page
        foreach (var path in unknown) Assert.Equal(HttpStatusCode.NotFound, (await visitor.Get(path)).Status);

        await Execute(TestDatabase.Admin, "DELETE FROM staff_sessions");

        foreach (var path in LockedRoutes(app).Concat(unknown)) AssertSentToSignIn(await visitor.Get(path));
        // A known address with a method it doesn't have has no page either
        AssertSentToSignIn(await visitor.Post([], "/staff.css"));
        foreach (var path in new[] { "/sign-in", "/health", "/staff.css" })
        {
            Assert.Equal(HttpStatusCode.OK, (await visitor.Get(path)).Status);
        }
    }

    // The sign-out button must not be offered where the session wasn't checked
    [Fact]
    public async Task OnlySignedInPagesOfferSignOut()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await SignedIn(app, mei);
        const string form = "action=\"/sign-out\"";

        Assert.Contains(form, (await visitor.Get("/")).Page);
        Assert.DoesNotContain(form, (await visitor.Get("/sign-in")).Page);
        await visitor.SignIn("mei", Password);
        Assert.DoesNotContain(form, (await visitor.Get("/sign-in/code")).Page);
    }

    // SEC-4. Another site can make a browser send a form or open a link, but can't read
    // the token from our page. The cookies are sent here as if SameSite had failed.
    [Fact]
    public async Task AnotherSiteCannotSignSomeoneOut()
    {
        var (mei, lin) = (await AddStaff("mei"), await AddStaff("lin"));
        await using var app = Start();
        var visitor = await SignedIn(app, mei);
        var genuine = (await visitor.SignOutForm()).Fields[Visitor.TokenField];
        var (linsBrowser, linsForm) = await (await SignedIn(app, lin)).SignOutForm();
        var linsCookie = linsBrowser.Cookies.Single(pair => pair.Key.StartsWith(AntiforgeryCookie));
        var log = await Log();

        var empty = new Dictionary<string, string>();
        foreach (var (browser, fields) in new[]
        {
            (visitor, empty),
            (visitor, new() { [Visitor.TokenField] = "planted" }),
            (visitor, linsForm),
            // With the cookie that goes with it too, as another site on the same domain could plant
            (visitor.With(linsCookie.Key, linsCookie.Value), linsForm),
            // A real token, without the cookie that goes with it
            (visitor.Without(linsCookie.Key), new() { [Visitor.TokenField] = genuine }),
        })
        {
            var reply = await browser.Post(fields, "/sign-out");
            Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
            Assert.Empty(reply.SetCookies);
        }
        // A token in the address doesn't count either
        Assert.Equal(HttpStatusCode.BadRequest, (await visitor.Post(empty, $"/sign-out?{Visitor.TokenField}={Uri.EscapeDataString(genuine)}")).Status);
        // A link or a picture
        var link = await visitor.Get("/sign-out");
        Assert.Equal((HttpStatusCode.Redirect, "/"), (link.Status, link.Location));

        Assert.Contains(StaffArea, (await visitor.Get("/")).Page);
        Assert.Equal(log, await Log());
        AssertSentToSignIn(await visitor.SignOut());
    }

    [Fact]
    public async Task SignedInPagesRefuseToBeFramed()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await SignedIn(app, mei);
        using var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", $"{SessionCookie}={visitor.Cookies[SessionCookie]}");

        foreach (var path in new[] { "/", "/sign-out" })
        {
            using var response = await client.GetAsync(path, Cancel);
            Assert.Contains("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
            Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
            // Not enough to stop Back showing the page after signing out. The next test covers that.
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        }
    }

    // Chrome keeps a no-store page for Back all the same. This shows only that browsers are
    // told to drop it, by a file that each page loads before it is shown.
    [Fact]
    public async Task TheStylesheetClearsPagesKeptForBack()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await SignedIn(app, mei);
        var error = await visitor.Post([], "/sign-out");
        Assert.Equal(HttpStatusCode.BadRequest, error.Status);

        foreach (var page in new[] { (await visitor.Get("/")).Page, (await visitor.Get("/sign-in")).Page, error.Page })
        {
            Assert.Contains("<link rel=\"stylesheet\" href=\"/staff.css\">", page.Split("</head>")[0]);
        }
        using var client = app.CreateClient(new() { BaseAddress = new("https://localhost") });
        using var styles = await client.GetAsync("/staff.css", Cancel);
        Assert.Equal(HttpStatusCode.OK, styles.StatusCode);
        Assert.Equal("text/css", styles.Content.Headers.ContentType?.MediaType);
        Assert.True(styles.Headers.TryGetValues("Clear-Site-Data", out var cleared), "The stylesheet doesn't clear anything");
        // The quotes are part of it. Nothing more, as cookies would sign everyone out.
        Assert.Equal("\"cache\"", Assert.Single(cleared));
    }

    // The one action that carries on without its entry
    [Theory]
    [InlineData("hidden")]
    [InlineData("fails while saving")]
    public async Task SignOutWorksWhenTheLogDoesNot(string how)
    {
        var mei = await AddStaff("mei");
        using var output = new Output();
        await using var app = Start(output: output);
        var visitor = await SignedIn(app, mei);
        var stolen = visitor.Copy();

        await WithBrokenLog(how, async () => AssertSentToSignIn(await visitor.SignOut()));

        Assert.False(visitor.Cookies.ContainsKey(SessionCookie));
        AssertSentToSignIn(await stolen.Get("/"));
        Assert.Contains("Security log entry not saved: signed_out succeeded", output.Text);
    }

    // Off before the session is checked, then failing between the check and the end
    [Theory]
    [InlineData("ALTER ROLE staff_app NOLOGIN", "ALTER ROLE staff_app LOGIN")]
    [InlineData("REVOKE DELETE ON staff_sessions FROM staff_app", "GRANT DELETE ON staff_sessions TO staff_app")]
    public async Task IfTheDatabaseFailsDuringSignOutThePersonIsNotToldTheyAreSignedOut(string off, string on)
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await SignedIn(app, mei);
        var (ready, fields) = await visitor.SignOutForm();

        await Execute(TestDatabase.Admin, off);
        try
        {
            var reply = await ready.Post(fields, "/sign-out");
            Assert.Equal(HttpStatusCode.InternalServerError, reply.Status);
            Assert.Contains("<h1>That didn't work.</h1>", WebUtility.HtmlDecode(reply.Page));
            Assert.DoesNotContain("signed out", reply.Page, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(reply.SetCookies);
        }
        finally { await Execute(TestDatabase.Admin, on); }

        // Known limit: it works again, until its time runs out
        Assert.Contains(StaffArea, (await visitor.Get("/")).Page);
        Assert.DoesNotContain(await Log(), line => line.StartsWith("signed_out"));
        clock.Move(TimeSpan.FromMinutes(30));
        AssertSentToSignIn(await visitor.Get("/"));
    }

    [Fact]
    public async Task WithTheDatabaseOffLockedPagesFailAndOpenOnesStillLoad()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await SignedIn(app, mei);

        await Execute(TestDatabase.Admin, "ALTER ROLE staff_app NOLOGIN");
        try
        {
            foreach (var path in new[] { "/", "/nothing-here" })
            {
                var reply = await visitor.Get(path);
                Assert.Equal(HttpStatusCode.InternalServerError, reply.Status);
                Assert.DoesNotContain(StaffArea, reply.Page);
            }
            foreach (var path in new[] { "/sign-in", "/health", "/staff.css" })
            {
                Assert.Equal(HttpStatusCode.OK, (await visitor.Get(path)).Status);
            }
        }
        finally { await Execute(TestDatabase.Admin, "ALTER ROLE staff_app LOGIN"); }
    }

    // One transaction for the code, the entry and the session
    [Theory]
    [InlineData("refused")]
    [InlineData("fails while saving")]
    public async Task IfTheSessionIsNotSavedTheCodeIsNotUsedUp(string how)
    {
        var mei = await AddStaff("mei");
        var clock = new Clock();
        await using var app = Start(clock);
        var visitor = await PastPassword(app);
        var (stored, log) = (await StoredCodes(), await Log());
        var (off, on) = how == "refused"
            ? ("REVOKE INSERT ON staff_sessions FROM staff_app", "GRANT INSERT ON staff_sessions TO staff_app")
            : ("""
                CREATE FUNCTION planted() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'planted'; END $$;
                CREATE CONSTRAINT TRIGGER planted AFTER INSERT ON staff_sessions
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION planted()
                """, "DROP FUNCTION planted() CASCADE");

        await Execute(TestDatabase.Admin, off);
        try
        {
            foreach (var reply in new[] { await visitor.Code(clock.Code(mei)), await visitor.Recovery(mei.Codes[0]) })
            {
                Assert.Equal(HttpStatusCode.InternalServerError, reply.Status);
                Assert.Empty(reply.SetCookies);
            }
        }
        finally { await Execute(TestDatabase.Admin, on); }

        Assert.Equal(0, await LastStep());
        Assert.Equal(stored, await StoredCodes());
        Assert.Equal(log, await Log());
        Assert.Equal(0, await Sessions());
        foreach (var kind in new[] { "code", "recovery-code" })
        {
            var (ready, fields) = await visitor.Ready(kind, kind == "code" ? clock.Code(mei) : mei.Codes[0]);
            AssertSession(true, ready, await ready.Post(fields));
        }
    }

    [Fact]
    public async Task AWrongCodeOrAnUnsavedEntryLeavesNoSession()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        var visitor = await PastPassword(app);

        AssertSession(false, visitor, await visitor.Code("planted"));
        foreach (var how in new[] { "hidden", "fails while saving" })
        {
            await WithBrokenLog(how, async () => await visitor.Recovery(mei.Codes[0]));
        }

        Assert.Equal(0, await Sessions());
    }

    // On a real port, as the test server has no size limit
    [Fact]
    public async Task ASignOutFormOver8KbIsRefused()
    {
        var mei = await AddStaff("mei");
        await using var app = Start();
        app.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        app.StartServer();
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = app.ClientOptions.BaseAddress };
        var visitor = new Visitor(client);
        await visitor.SignIn("mei", Password);
        AssertSession(true, visitor, await visitor.Recovery(mei.Codes[0]));

        foreach (var (size, works) in new[] { (8193, false), (8192, true) })
        {
            var (ready, fields) = await visitor.SignOutForm();
            var length = (await new FormUrlEncodedContent(fields).ReadAsByteArrayAsync(Cancel)).Length;
            fields["more"] = new string('x', size - length - "&more=".Length);
            var reply = await ready.Post(fields, "/sign-out");
            if (works) AssertSentToSignIn(reply);
            else Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        }
    }

    // Always Secure would stop the form being made at http://127.0.0.1
    [Theory]
    [InlineData("https://localhost", true)]
    [InlineData("http://localhost", false)]
    public async Task TheAntiforgeryCookieIsSecureOverHttps(string address, bool secure)
    {
        await using var app = Start();
        using var client = app.CreateClient(new() { BaseAddress = new(address), HandleCookies = false });

        using var response = await client.GetAsync("/sign-in", Cancel);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var parts = Assert.Single(response.Headers.GetValues("Set-Cookie")).Split("; ");
        Assert.StartsWith(AntiforgeryCookie, parts[0]);
        string[] expected = ["httponly", "path=/", "samesite=strict"];
        Assert.Equal(secure ? [.. expected, "secure"] : expected, parts[1..].Order(StringComparer.Ordinal));
    }

    // SEC-8, for sessions. A copy of the database mustn't give a way in either.
    [Fact]
    public async Task NoSessionTokenIsLeftAnywhereButInTheCookie()
    {
        var mei = await AddStaff("mei");
        using var output = new Output();
        await using var app = Start(output: output);
        var visitors = new List<Visitor>();
        for (var i = 0; i < 3; i++) visitors.Add(await SignedIn(app, mei, i));
        var tokens = visitors.Select(visitor => TokenOf(app, visitor)).ToArray();
        var cookies = visitors.Select(visitor => visitor.Cookies[SessionCookie]).ToArray();
        var pages = new List<string>();

        Assert.All(tokens, token => Assert.Equal(32, Convert.FromBase64String(token).Length));
        Assert.Equal(3, tokens.Distinct().Count());
        var hashes = tokens.Select(token => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))).ToArray();
        Assert.Equal(hashes.Order(StringComparer.Ordinal), await TestDatabase.Scalar<string[]>(
            TestDatabase.Admin, "SELECT array_agg(token_hash::text ORDER BY token_hash COLLATE \"C\") FROM staff_sessions"));
        var stored = await TestDatabase.Scalar<string>(TestDatabase.Admin, "SELECT string_agg(s::text, ' ') FROM staff_sessions AS s");

        // Every way it can go wrong, so that Postgres prints the statements it refuses
        pages.Add((await visitors[0].Get("/")).Page);
        foreach (var (off, on) in new[]
        {
            ("REVOKE UPDATE (last_used_at) ON staff_sessions FROM staff_app", "GRANT UPDATE (last_used_at) ON staff_sessions TO staff_app"),
            ("REVOKE DELETE ON staff_sessions FROM staff_app", "GRANT DELETE ON staff_sessions TO staff_app"),
        })
        {
            var (ready, fields) = await visitors[0].SignOutForm();
            await Execute(TestDatabase.Admin, off);
            try { pages.Add((await ready.Post(fields, "/sign-out")).Page); }
            finally { await Execute(TestDatabase.Admin, on); }
        }
        await WithBrokenLog("hidden", async () => pages.Add((await visitors[1].SignOut()).Page));
        pages.Add((await visitors[2].SignOut()).Page);

        // Shows each output was being read, and that Postgres's has caught up
        Assert.Contains("A request failed: Npgsql.PostgresException 42501", output.Text);
        Assert.Contains("Security log entry not saved: signed_out succeeded", output.Text);
        var postgres = (await TestDatabase.Compose("logs", "--no-color", "postgres")).Output;
        Assert.Contains("permission denied for table staff_sessions", postgres);
        var rows = await Rows("security_log::text", "security_log");
        Assert.Contains(rows, row => row.Contains("signed_out"));

        Assert.All(tokens, token => Assert.DoesNotContain(token, stored));
        foreach (var secret in (string[])[.. tokens, .. cookies, .. hashes])
        {
            Assert.All([.. pages, .. rows, output.Text, postgres], text => Assert.DoesNotContain(secret, text));
        }
    }

    private static async Task<Visitor> SignedIn(WebApplicationFactory<Program> app, Staff staff, int recoveryCode = 0)
    {
        var visitor = await PastPassword(app, staff.Account.UserName!);
        AssertSession(true, visitor, await visitor.Recovery(staff.Codes[recoveryCode]));
        return visitor;
    }

    // Read with the running app's own keys, as nobody else can
    private static string TokenOf(WebApplicationFactory<Program> app, Visitor visitor)
    {
        var options = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = options.TicketDataFormat.Unprotect(visitor.Cookies[SessionCookie]);
        return ticket!.Principal.FindFirst("session")!.Value;
    }

    private static AccountCommands Tool(Answers terminal, FakeBreachService? web = null) =>
        new(terminal, TestDatabase.Accounts, TwoFactorKey.ForThisRun, web ?? new());

    private static async Task Command(string command, string[] answers)
    {
        var terminal = new Answers(answers);
        Assert.True(await Tool(terminal).Run(command) == 0, terminal.Text);
    }

    private static Task<long> Sessions() => TestDatabase.Scalar<long>(TestDatabase.Admin, "SELECT count(*) FROM staff_sessions");

    // Runs the statement, then the action, and only then lets go
    private static async Task WhileHolding(string statement, Func<Task> action)
    {
        await using var holder = new NpgsqlConnection(TestDatabase.Admin);
        await holder.OpenAsync(Cancel);
        await using var transaction = await holder.BeginTransactionAsync(Cancel);
        await Execute(holder, statement);
        await action();
        await transaction.CommitAsync(Cancel);
    }

    private static async Task UntilWaiting(int count)
    {
        for (var tries = 0; await Waiting() < count; tries++)
        {
            Assert.True(tries < 500, "The requests never waited");
            await Task.Delay(10, Cancel);
        }

        static Task<long> Waiting() => TestDatabase.Scalar<long>(TestDatabase.Admin,
            "SELECT count(*) FROM pg_stat_activity WHERE usename IN ('staff_app', 'staff_accounts') AND wait_event_type = 'Lock'");
    }

    private sealed partial class Visitor
    {
        public async Task<(Visitor Visitor, Dictionary<string, string> Fields)> SignOutForm()
        {
            var copy = Copy();
            return (copy, new() { [TokenField] = await copy.FormToken("/") });
        }

        public async Task<Reply> SignOut() => await Post(new() { [TokenField] = await FormToken("/") }, "/sign-out");
    }
}
