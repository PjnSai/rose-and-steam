using System.Net;
using System.Runtime.CompilerServices;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// What the web app won't start without. TestDatabase takes these away from the programs
// it starts.
internal static class TestSettings
{
    public static readonly Dictionary<string, string> All = new()
    {
        ["Proxy__AddressHeader"] = "none",
        // Cloudflare's public test keys, so that even a mistake uses no real one
        ["Turnstile__SiteKey"] = "1x00000000000000000000AA",
        ["Turnstile__SecretKey"] = "1x0000000000000000000000000000000AA",
    };

    [ModuleInitializer]
    internal static void Set()
    {
        foreach (var (name, value) in All) Environment.SetEnvironmentVariable(name, value);
        // Nothing listens there, so a test that forgets its fake can't reach the real service
        Environment.SetEnvironmentVariable("HTTPS_PROXY", "http://127.0.0.1:1");
    }
}

public class OutsideCallTests
{
    [Fact]
    public async Task TheRealServicesCannotBeReachedFromTheTests()
    {
        foreach (var web in new[] { BotCheck.Web(), BreachedPasswords.Web() })
        {
            using var client = new HttpClient(web) { Timeout = TimeSpan.FromSeconds(10) };
            var error = await Assert.ThrowsAsync<HttpRequestException>(
                () => client.GetAsync("https://challenges.cloudflare.com/", TestContext.Current.CancellationToken));
            Assert.Contains("127.0.0.1:1", error.Message);
        }
    }
}
