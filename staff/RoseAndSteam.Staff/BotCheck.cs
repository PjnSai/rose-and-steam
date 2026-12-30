using System.Net;
using System.Text.Json;

namespace RoseAndSteam.Staff;

public enum BotAnswer
{
    Passed,
    Failed,
    // The visitor hasn't done the check yet
    Missing,
    // Cloudflare can't say, so sign-in carries on without it
    Down,
}

// Cloudflare Turnstile. Whether it is down is decided only by a question that holds
// nothing from a visitor, so no token can make it look down.
public class BotCheck(string? siteKey, string? secretKey, HttpMessageHandler web, TimeProvider clock)
{
    // The name Cloudflare's script gives the field it adds to the form
    public const string Field = "cf-turnstile-response";

    private static readonly Uri Address = new("https://challenges.cloudflare.com/turnstile/v0/siteverify");

    private readonly string secretKey = Needed(secretKey, "Turnstile__SecretKey");
    // Shared by everyone, and only one at a time asks for a new one
    private readonly SemaphoreSlim asking = new(1);
    private Kept? kept;

    public string SiteKey { get; } = Needed(siteKey, "Turnstile__SiteKey");

    // A plain client, as the ones .NET makes for an app print each call
    public static HttpMessageHandler Web() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        // Or it would never notice that the name points somewhere new
        PooledConnectionLifetime = Limits.BotCheckKept,
    };

    public async Task<BotAnswer> Check(string token)
    {
        if (token.Length > Limits.BotTokenLength) return BotAnswer.Failed;
        if ((await IsUp()).Down) return BotAnswer.Down;
        if (token == "") return BotAnswer.Missing;
        // Anything unclear is a failure, as the token could be the cause
        return await Ask(token) == Reply.Yes ? BotAnswer.Passed : BotAnswer.Failed;
    }

    // Once for each kept answer, however many sign in during it
    public async Task LogOutage(Func<Task> write)
    {
        if (kept is not { Down: true } outage || Interlocked.Exchange(ref outage.Logged, 1) == 1) return;
        try { await write(); }
        catch
        {
            outage.Logged = 0;
            throw;
        }
    }

    private async Task<Kept> IsUp()
    {
        if (Current() is { } known) return known;
        await asking.WaitAsync();
        try
        {
            // Another may have asked meanwhile
            if (Current() is { } justAsked) return justAsked;
            var down = await Ask(null) == Reply.Unclear;
            return kept = new(down, clock.GetUtcNow());
        }
        finally { asking.Release(); }

        Kept? Current() => kept is { } last && clock.GetUtcNow() - last.At < Limits.BotCheckKept ? last : null;
    }

    private async Task<Reply> Ask(string? token)
    {
        var fields = new Dictionary<string, string> { ["secret"] = secretKey };
        if (token is not null) fields["response"] = token;
        try
        {
            using var client = new HttpClient(web, disposeHandler: false)
            {
                Timeout = Limits.BotCheckTime,
                MaxResponseContentBufferSize = Limits.BotCheckBytes,
            };
            using var response = await client.PostAsync(Address, new FormUrlEncodedContent(fields));
            return Meaning(response.StatusCode, await response.Content.ReadAsByteArrayAsync());
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException) { return Reply.Unclear; }
    }

    // docs/architecture.md lists what counts as down. Keep them the same.
    private static Reply Meaning(HttpStatusCode status, byte[] body)
    {
        var (success, codes) = Read(body);
        // Its own fault, or our key is wrong
        if (codes.Any(code => code is "internal-error" or "missing-input-secret" or "invalid-input-secret")) return Reply.Unclear;
        return (int)status switch
        {
            200 when success is not null => success.Value ? Reply.Yes : Reply.No,
            // It is up, but refused what was sent, or how often
            >= 400 and < 500 => Reply.No,
            _ => Reply.Unclear,
        };
    }

    private static (bool? Success, string[] Codes) Read(byte[] body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return (null, []);
            bool? success = json.RootElement.TryGetProperty("success", out var said) && said.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? said.ValueKind == JsonValueKind.True
                : null;
            string[] codes = json.RootElement.TryGetProperty("error-codes", out var list) && list.ValueKind == JsonValueKind.Array
                ? [.. list.EnumerateArray().Where(code => code.ValueKind == JsonValueKind.String).Select(code => code.GetString()!)]
                : [];
            return (success, codes);
        }
        // The second is for text that isn't valid Unicode
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return (null, []); }
    }

    private static string Needed(string? key, string setting) => string.IsNullOrWhiteSpace(key)
        ? throw new Refusal($"{setting} must be set. For local work, staff/local.ps1 gives Cloudflare's public test keys.")
        : key;

    private enum Reply { Yes, No, Unclear }

    private sealed record Kept(bool Down, DateTimeOffset At)
    {
        public int Logged;
    }
}
