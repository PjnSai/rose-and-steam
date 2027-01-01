using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// STAFF-3 and SEC-10: everything is refused unless it is on this list as open
public class RouteTests(WebApplicationFactory<Program> plain) : LogDatabase, IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> app =
        plain.WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:App", TestDatabase.App));

    // Adding a route means adding it here, on purpose. "Index" is .NET's second
    // name for the front page.
    private static readonly string[] Approved =
    [
        "/ locked",
        "/Index locked",
        "/fonts/poppins-400.woff2 open",
        "/fonts/poppins-500.woff2 open",
        "/health open",
        "/sign-in open",
        "/sign-in/code locked",
        "/sign-out locked",
        "/staff.css open",
    ];

    private static readonly string[] Unknown =
    [
        "/nothing-here", "/sign-in/nothing-here", "/SignIn", "/register", "/Identity/Account/Register",
        "/wwwroot/staff.css", "/appsettings.json", "/health/nothing-here",
    ];

    private static readonly string[] Methods = ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"];

    [Fact]
    public void TheAppHasTheApprovedRoutesAndNoOthers() =>
        Assert.Equal(Approved, Routes().Order(StringComparer.Ordinal));

    [Fact]
    public async Task EveryOtherAddressIsRefusedWhenSignedOut()
    {
        using var client = Client();
        // From the app itself, so a new route is tried even before it is approved
        foreach (var path in Locked().Concat(Unknown))
        {
            foreach (var method in Methods) await AssertRefused(client, method, path);
        }
    }

    [Fact]
    public async Task TheOpenRoutesOpenWhenSignedOut()
    {
        using var client = Client();
        foreach (var route in Approved.Where(route => route.EndsWith(" open")))
        {
            using var response = await client.GetAsync(route.Split(' ')[0], TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    // Without this, a lock that refused everyone would pass
    [Fact]
    public async Task AFullSessionOpensTheStaffArea()
    {
        using var client = Client(await Session(new Claim("amr", "mfa")));
        using var response = await client.GetAsync("/", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<h1>Staff area</h1>", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ASessionWithoutTheCodeStepOpensNothing()
    {
        var token = await SessionRow();
        foreach (var claims in new Claim[][] { [], [new("amr", "pwd")], [new("amr", "MFA")], [new("mfa", "amr")] })
        {
            using var client = Client(await Cookie(token, claims));
            // Every locked route, as a new page could bring a weaker rule of its own
            foreach (var path in Locked().Concat(Unknown)) await AssertRefused(client, "GET", path);
        }
        // The same session with the claim, so nothing else about it was refused
        await AssertOpens(await Cookie(token, new Claim("amr", "mfa")));
    }

    // UseStaticFiles would open the whole folder without adding a route to the list
    [Fact]
    public async Task AFileInTheWebFolderIsNotOpenedByBeingThere()
    {
        var folder = Directory.CreateTempSubdirectory("web-folder-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "staff.css"), "planted-styles", TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "planted.txt"), "planted", TestContext.Current.CancellationToken);
            folder.CreateSubdirectory("more");
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "more", "planted.css"), "planted", TestContext.Current.CancellationToken);
            await using var other = app.WithWebHostBuilder(host => host.ConfigureServices(
                (context, _) => context.HostingEnvironment.WebRootFileProvider = new PhysicalFileProvider(folder.FullName)));
            using var client = other.CreateClient(new() { AllowAutoRedirect = false });

            // Shows this folder is the one in use
            Assert.Equal("planted-styles", await client.GetStringAsync("/staff.css", TestContext.Current.CancellationToken));
            await AssertRefused(client, "GET", "/planted.txt");
            await AssertRefused(client, "GET", "/more/planted.css");
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public async Task ADamagedSessionOpensNothing()
    {
        var session = await Session(new Claim("amr", "mfa"));
        using var client = Client(session[..^10] + "AAAAAAAAAA");
        await AssertRefused(client, "GET", "/");
        // Undamaged, it works
        await AssertOpens(session);
    }

    // A page marked [Authorize] uses the default rule, which .NET sets to any session
    [Fact]
    public void TheDefaultRuleIsAsStrictAsTheOneForEverythingElse()
    {
        var options = app.Services.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
        Assert.NotNull(options.FallbackPolicy);
        Assert.Equal(options.FallbackPolicy.Requirements.Select(rule => $"{rule}"),
            options.DefaultPolicy.Requirements.Select(rule => $"{rule}"));
    }

    private static async Task AssertRefused(HttpClient client, string method, string path)
    {
        // An address can hold a token, so it must not be carried to the next page
        using var request = new HttpRequestMessage(new(method), $"{path}?planted=token");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.True(response.StatusCode == HttpStatusCode.Redirect, $"{method} {path} gave {response.StatusCode}");
        Assert.Equal("/sign-in", response.Headers.Location?.OriginalString);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private async Task AssertOpens(string session)
    {
        using var client = Client(session);
        using var response = await client.GetAsync("/", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private string[] Locked()
    {
        var locked = Routes().Where(route => route.EndsWith(" locked")).Select(route => route.Split(' ')[0]).ToArray();
        Assert.NotEmpty(locked);
        return locked;
    }

    private string[] Routes() => [.. app.Services.GetRequiredService<EndpointDataSource>().Endpoints
        .Select(endpoint => (endpoint is RouteEndpoint route ? "/" + route.RoutePattern.RawText?.TrimStart('/') : $"{endpoint}")
            + (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null ? " locked" : " open"))
        .Distinct()];

    // Signed here with the running app's own keys. The app has no way to ask for one.
    private async Task<string> Session(params Claim[] claims) => await Cookie(await SessionRow(), claims);

    // What the server keeps for a session that has just started
    private static async Task<string> SessionRow()
    {
        var mei = await AddAccount("mei");
        await Execute(TestDatabase.Admin, "UPDATE \"AspNetUsers\" SET \"TwoFactorEnabled\" = true");
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await Execute(TestDatabase.Admin,
            "INSERT INTO staff_sessions (token_hash, account_id, started_at, last_used_at) VALUES ($1, $2, $3, $3)",
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))), mei.Id, DateTimeOffset.UtcNow);
        return token;
    }

    private async Task<string> Cookie(string token, params Claim[] claims)
    {
        var scheme = await app.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetDefaultAuthenticateSchemeAsync();
        Assert.NotNull(scheme);
        var options = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(scheme.Name);
        var person = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Name, "mei"), new("session", token), .. claims], scheme.Name));
        var ticket = new AuthenticationTicket(person,
            new() { IssuedUtc = DateTimeOffset.UtcNow, ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5) }, scheme.Name);
        return $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}";
    }

    private HttpClient Client(string? session = null)
    {
        var client = app.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = false });
        if (session is not null) client.DefaultRequestHeaders.Add("Cookie", session);
        return client;
    }
}
