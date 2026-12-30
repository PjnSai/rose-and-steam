using System.Diagnostics;
using System.Net;
using System.Web;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// Stands in for Cloudflare. It gets what was sent, with null for no token.
public sealed class FakeBotService(Func<string?, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
{
    public const string Token = "planted-good-token";
    private int now;

    // Says yes only to that token
    public FakeBotService() : this(token => token == Token ? Yes : No("invalid-input-response")) { }
    public FakeBotService(Func<string?, (HttpStatusCode, string)> reply) : this((token, _) => Task.FromResult(Reply(reply(token)))) { }

    public static (HttpStatusCode, string) Yes => (HttpStatusCode.OK, """{"success":true,"hostname":"example.com","error-codes":[]}""");
    public static (HttpStatusCode, string) No(string code) => (HttpStatusCode.OK, $$"""{"success":false,"error-codes":["{{code}}"]}""");
    public static (HttpStatusCode, string) Off => (HttpStatusCode.ServiceUnavailable, "");
    public static HttpResponseMessage Reply((HttpStatusCode Status, string Body) reply) =>
        new(reply.Status) { Content = new StringContent(reply.Body) };

    public List<string> Sent { get; } = [];
    public int MostAtOnce { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var body = await request.Content!.ReadAsStringAsync(cancel);
        lock (Sent)
        {
            Sent.Add($"{request.Method} {request.RequestUri} {body}");
            MostAtOnce = Math.Max(MostAtOnce, ++now);
        }
        try { return await reply(HttpUtility.ParseQueryString(body)["response"], cancel); }
        finally { lock (Sent) now--; }
    }
}

// What Cloudflare's answers mean. Needs no database.
public class BotCheckTests
{
    private const string Good = FakeBotService.Token;
    private readonly SetClock clock = new();

    [Fact]
    public async Task ATokenIsPassedOnlyIfCloudflareSaysSo()
    {
        var service = new FakeBotService();
        var check = Check(service);

        Assert.Equal(BotAnswer.Passed, await check.Check(Good));
        Assert.Equal(BotAnswer.Failed, await check.Check("planted-other"));
        Assert.Equal(BotAnswer.Missing, await check.Check(""));
    }

    // Nothing else, such as the visitor's address, goes to Cloudflare
    [Fact]
    public async Task OnlyTheSecretKeyAndTheTokenAreSent()
    {
        var service = new FakeBotService();
        await Check(service).Check(Good);

        const string start = "POST https://challenges.cloudflare.com/turnstile/v0/siteverify secret=planted-secret";
        // First whether it is up, with nothing from the visitor
        Assert.Equal([start, $"{start}&response={Good}"], service.Sent);
    }

    // It would carry on to wherever the reply said
    [Fact]
    public void RedirectsAreNotFollowed()
    {
        using var web = Assert.IsType<SocketsHttpHandler>(BotCheck.Web());
        Assert.False(web.AllowAutoRedirect);
    }

    // Every reply that counts as down, listed in docs/architecture.md
    public static TheoryData<string> DownReplies =>
        ["NO CONNECTION", "SLOW", "500", "503", "302", "not json", "", "[]", "{}", """{"success":"true"}""", "TOO BIG",
            "ODD ENCODING", "BROKEN TEXT", "internal-error", "missing-input-secret", "invalid-input-secret"];

    [Theory]
    [MemberData(nameof(DownReplies))]
    public async Task TheseRepliesMeanItIsDown(string kind)
    {
        var service = Service(kind, onlyWithAToken: false);
        var check = Check(service);
        var watch = Stopwatch.StartNew();

        Assert.Equal(BotAnswer.Down, await check.Check(""));
        // A silent service is given five seconds
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"It took {watch.Elapsed}");
        Assert.Equal(BotAnswer.Down, await check.Check(Good));
        // The second used the kept answer
        Assert.Single(service.Sent);
    }

    // The same replies, but only when a visitor's token was sent. A token that upsets
    // the service must not turn the check off.
    [Theory]
    [MemberData(nameof(DownReplies))]
    public async Task NoTokenCanMakeItLookDown(string kind)
    {
        var check = Check(Service(kind, onlyWithAToken: true));
        Assert.Equal(BotAnswer.Failed, await check.Check(Good));
        Assert.Equal(BotAnswer.Missing, await check.Check(""));
    }

    // It answered, so it is up. Too many tries from visitors could bring a 429.
    [Theory]
    [InlineData("400")]
    [InlineData("403")]
    [InlineData("429")]
    [InlineData("missing-input-response")]
    [InlineData("invalid-input-response")]
    [InlineData("bad-request")]
    [InlineData("timeout-or-duplicate")]
    [InlineData("planted-new-code")]
    public async Task TheseRepliesMeanItIsUp(string kind)
    {
        var check = Check(Service(kind, onlyWithAToken: false));
        Assert.Equal(BotAnswer.Missing, await check.Check(""));
        Assert.Equal(BotAnswer.Failed, await check.Check(Good));
    }

    [Fact]
    public async Task ATokenOver2048CharactersIsRefusedWithoutACall()
    {
        var service = new FakeBotService(_ => FakeBotService.Yes);
        var check = Check(service);

        Assert.Equal(BotAnswer.Failed, await check.Check(new('x', 2049)));
        Assert.Empty(service.Sent);
        Assert.Equal(BotAnswer.Passed, await check.Check(new('x', 2048)));

        // Nor does an outage let one past
        check = Check(new FakeBotService(_ => FakeBotService.Off));
        Assert.Equal(BotAnswer.Down, await check.Check(""));
        Assert.Equal(BotAnswer.Failed, await check.Check(new('x', 2049)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhetherItIsUpIsAskedOnceAMinute(bool up)
    {
        var service = new FakeBotService(_ => up ? FakeBotService.No("missing-input-response") : FakeBotService.Off);
        var check = Check(service);
        var expected = up ? BotAnswer.Missing : BotAnswer.Down;

        for (var i = 0; i < 20; i++) Assert.Equal(expected, await check.Check(""));
        clock.Move(TimeSpan.FromSeconds(59));
        Assert.Equal(expected, await check.Check(""));
        Assert.Single(service.Sent);

        clock.Move(TimeSpan.FromSeconds(1));
        for (var i = 0; i < 20; i++) Assert.Equal(expected, await check.Check(""));
        Assert.Equal(2, service.Sent.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ManyAtOnceShareOneCall(bool up)
    {
        var go = new TaskCompletionSource();
        var service = new FakeBotService(async (_, _) =>
        {
            await go.Task;
            return FakeBotService.Reply(up ? FakeBotService.No("missing-input-response") : FakeBotService.Off);
        });
        var check = Check(service);

        var tries = Enumerable.Range(0, 50).Select(_ => Task.Run(() => check.Check(""))).ToArray();
        await Task.Delay(200, TestContext.Current.CancellationToken);
        go.SetResult();

        Assert.All(await Task.WhenAll(tries), answer => Assert.Equal(up ? BotAnswer.Missing : BotAnswer.Down, answer));
        Assert.Single(service.Sent);
        Assert.Equal(1, service.MostAtOnce);
    }

    [Fact]
    public async Task AnOutageIsLoggedOnceForEachKeptAnswer()
    {
        var up = false;
        var check = Check(new FakeBotService(_ => up ? FakeBotService.Yes : FakeBotService.Off));
        var entries = 0;
        Task Log() => check.LogOutage(() => { Interlocked.Increment(ref entries); return Task.CompletedTask; });

        await check.Check("");
        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(Log)));
        Assert.Equal(1, entries);

        clock.Move(TimeSpan.FromMinutes(1));
        await check.Check("");
        await Log();
        await Log();
        Assert.Equal(2, entries);

        // Up again, so nothing to log
        up = true;
        clock.Move(TimeSpan.FromMinutes(1));
        await check.Check("");
        await Log();
        Assert.Equal(2, entries);
    }

    // No entry, no action, so the next try must write it
    [Fact]
    public async Task AnOutageEntryThatFailsIsTriedAgain()
    {
        var check = Check(new FakeBotService(_ => FakeBotService.Off));
        await check.Check("");
        await Assert.ThrowsAsync<InvalidOperationException>(() => check.LogOutage(() => throw new InvalidOperationException()));

        var entries = 0;
        for (var i = 0; i < 2; i++) await check.LogOutage(() => { entries++; return Task.CompletedTask; });
        Assert.Equal(1, entries);
    }

    [Theory]
    [InlineData(null, "planted", "Turnstile__SiteKey")]
    [InlineData(" ", "planted", "Turnstile__SiteKey")]
    [InlineData("planted", null, "Turnstile__SecretKey")]
    [InlineData("planted", "", "Turnstile__SecretKey")]
    public void BothKeysMustBeSet(string? site, string? secret, string named)
    {
        var refusal = Assert.Throws<Refusal>(() => new BotCheck(site, secret, new FakeBotService(), clock));
        Assert.Contains(named, refusal.Message);
        Assert.DoesNotContain("planted", refusal.Message);
    }

    private BotCheck Check(FakeBotService service) => new("planted-site", "planted-secret", service, clock);

    // Otherwise it answers as Cloudflare does when it is up
    private static FakeBotService Service(string kind, bool onlyWithAToken) => new(async (token, cancel) =>
    {
        if (onlyWithAToken && token is null) return FakeBotService.Reply(FakeBotService.No("missing-input-response"));
        if (kind == "NO CONNECTION") throw new HttpRequestException("planted");
        if (kind == "SLOW") await Task.Delay(Timeout.Infinite, cancel);
        if (kind == "ODD ENCODING")
        {
            var odd = new HttpResponseMessage { Content = new ByteArrayContent("planted"u8.ToArray()) };
            odd.Content.Headers.TryAddWithoutValidation("Content-Type", "text/html; charset=planted");
            return odd;
        }
        if (kind == "BROKEN TEXT")
        {
            return new() { Content = new ByteArrayContent([.. "{\"success\":false,\"error-codes\":[\""u8, 0xff, .. "\"]}"u8]) };
        }
        return FakeBotService.Reply(kind switch
        {
            "TOO BIG" => (HttpStatusCode.OK, $$"""{"success":true,"more":"{{new string('x', 70_000)}}"}"""),
            _ when int.TryParse(kind, out var status) => ((HttpStatusCode)status, "planted"),
            "not json" or "" or "[]" or "{}" => (HttpStatusCode.OK, kind),
            _ when kind.StartsWith('{') => (HttpStatusCode.OK, kind),
            _ => FakeBotService.No(kind),
        });
    });
}

public sealed class SetClock : TimeProvider
{
    private DateTimeOffset now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => now;
    public void Move(TimeSpan by) => now += by;
}
