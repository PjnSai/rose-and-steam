using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// Stands in for the breached password service, so no test calls the real one
public sealed class FakeBreachService(Func<CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
{
    // Rows for passwords no test uses
    public const string OtherRows = "0018A45C4D1DEF81644B54AB7F969B88D65:3\r\n00D4F6E8FA6EECAD2A3AA415EEC418D38EC:2";

    public FakeBreachService(string rows = OtherRows, HttpStatusCode status = HttpStatusCode.OK)
        : this(_ => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(rows) })) { }

    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        Requests.Add(request);
        return reply(cancel);
    }
}

public class BreachedPasswordTests
{
    // "password", whose SHA-1 is 5BAA61E4C9B93F3F0682250B6CF8331B7EE68FD8
    private const string Password = "password";
    private const string Start = "5BAA6";
    private const string Rest = "1E4C9B93F3F0682250B6CF8331B7EE68FD8";

    [Fact]
    public async Task OnlyFiveCharactersOfTheHashAreSentAndPaddingIsAskedFor()
    {
        var service = new FakeBreachService();
        await new BreachedPasswords(service).Check(Password);

        var request = Assert.Single(service.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal($"https://api.pwnedpasswords.com/range/{Start}", request.RequestUri!.AbsoluteUri);
        Assert.Null(request.Content);
        Assert.Equal(["Add-Padding: true", "User-Agent: staff-account-tool"],
            request.Headers.Select(header => $"{header.Key}: {string.Join(' ', header.Value)}").Order());
    }

    // Worked out with sha1sum, from the text in UTF-8
    [Fact]
    public async Task OtherAlphabetsAreHashedAsUtf8()
    {
        var service = new FakeBreachService();
        await new BreachedPasswords(service).Check("crème 生日🎂");
        Assert.EndsWith("/range/C01F3", Assert.Single(service.Requests).RequestUri!.AbsoluteUri);
    }

    [Theory]
    [InlineData($"{Rest}:1")]
    [InlineData($"{Rest}:52256179")]
    [InlineData($"{FakeBreachService.OtherRows}\r\n{Rest}:9")]
    [InlineData($"{Rest}:9\r\n{FakeBreachService.OtherRows}")]
    [InlineData($"{Rest}:9\n{FakeBreachService.OtherRows}\n")]
    public async Task ABreachedPasswordIsRefused(string rows)
    {
        var refusal = await RefusalFrom(new FakeBreachService(rows));
        Assert.Contains("data breach", refusal);
    }

    [Theory]
    [InlineData(FakeBreachService.OtherRows)]
    [InlineData($"{FakeBreachService.OtherRows}\r\n{Rest}:0")]
    public async Task APasswordNotListedOrOnlyInPaddingIsAllowed(string rows) =>
        await new BreachedPasswords(new FakeBreachService(rows)).Check(Password);

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.Accepted)]
    public async Task AnyStatusButOkIsAFailure(HttpStatusCode status) =>
        AssertUnavailable(await RefusalFrom(new FakeBreachService(status: status)));

    [Theory]
    [InlineData("")]
    [InlineData("\r\n")]
    [InlineData("<html><body>Sign in to the Wi-Fi</body></html>")]
    [InlineData($"{FakeBreachService.OtherRows}\r\n<html>")]
    [InlineData($"{FakeBreachService.OtherRows}\r\n{Rest}")]
    [InlineData($"{FakeBreachService.OtherRows}\r\n{Rest}:")]
    [InlineData($"{FakeBreachService.OtherRows}\r\n{Rest}:many")]
    [InlineData($"{FakeBreachService.OtherRows}\r\n{Rest}:-1")]
    [InlineData($"{FakeBreachService.OtherRows}\r\n{Rest}0:1")]
    [InlineData($"{FakeBreachService.OtherRows}\r\n\r\n{FakeBreachService.OtherRows}")]
    public async Task AnEmptyOrOddReplyIsAFailure(string rows) =>
        AssertUnavailable(await RefusalFrom(new FakeBreachService(rows)));

    [Fact]
    public async Task AReplyOverTheSizeLimitIsAFailure()
    {
        const string row = "0018A45C4D1DEF81644B54AB7F969B88D65:3\r\n";
        // Without a length, so it is found only by reading
        static HttpResponseMessage Rows(int count) => new(HttpStatusCode.OK)
        {
            Content = new StreamContent(new ReplyBody(string.Concat(Enumerable.Repeat(row, count)))),
        };
        var (fits, tooLong) = (1_000_000 / row.Length, 1_000_000 / row.Length + 1);

        await new BreachedPasswords(new FakeBreachService(_ => Task.FromResult(Rows(fits)))).Check(Password);
        AssertUnavailable(await RefusalFrom(new FakeBreachService(_ => Task.FromResult(Rows(tooLong)))));
    }

    [Fact]
    public async Task NoConnectionIsAFailure() => AssertUnavailable(await RefusalFrom(
        new FakeBreachService(_ => throw new HttpRequestException($"planted {Start}"))));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AServiceThatNeverFinishesIsGivenFiveSeconds(bool startsItsReply)
    {
        var watch = Stopwatch.StartNew();
        AssertUnavailable(await RefusalFrom(new FakeBreachService(async cancel =>
        {
            if (!startsItsReply) await Task.Delay(Timeout.Infinite, cancel);
            return new(HttpStatusCode.OK) { Content = new StreamContent(new ReplyBody("", stalls: true)) };
        })));
        Assert.InRange(watch.Elapsed.TotalSeconds, 4.5, 8);
    }

    // The real connection, against a server on this computer
    [Fact]
    public async Task ARedirectIsNotFollowed()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var server = WebApplication.CreateSlimBuilder().Build();
        var followed = false;
        server.Urls.Add("http://127.0.0.1:0");
        server.MapGet("/", () => Results.Redirect("/elsewhere"));
        server.MapGet("/elsewhere", () => followed = true);
        await server.StartAsync(cancel);

        using var client = new HttpClient(BreachedPasswords.Web());
        using var response = await client.GetAsync(server.Urls.Single(), cancel);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.False(followed);
    }

    private static void AssertUnavailable(string refusal) => Assert.Contains("check didn't work", refusal);

    private static async Task<string> RefusalFrom(FakeBreachService service)
    {
        var refusal = await Assert.ThrowsAsync<Refusal>(() => new BreachedPasswords(service).Check(Password));
        foreach (var secret in new[] { $"\"{Password}\"", Start, Rest }) Assert.DoesNotContain(secret, refusal.ToString());
        return refusal.Message;
    }

    // A reply that doesn't say how long it is, and can stop part-way without ending
    private sealed class ReplyBody(string text, bool stalls = false) : MemoryStream(System.Text.Encoding.ASCII.GetBytes(text))
    {
        public override bool CanSeek => false;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            if (stalls) await Task.Delay(Timeout.Infinite, cancel);
            return await base.ReadAsync(buffer, cancel);
        }

        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancel)
        {
            var buffer = new byte[bufferSize];
            while (await ReadAsync(buffer, cancel) is var read and > 0) await destination.WriteAsync(buffer.AsMemory(0, read), cancel);
        }
    }
}
