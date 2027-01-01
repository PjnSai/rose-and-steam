using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using RoseAndSteam.Staff;
using RoseAndSteam.Staff.Data;
using RoseAndSteam.Staff.Pages;

if (args is ["clean-logs"]) return await CleanLogs.Run();
if (args is [("add-staff" or "remove-staff" or "reset-password" or "reset-2fa") and var action])
{
    return await new AccountCommands(new ConsoleTerminal(),
        Environment.GetEnvironmentVariable("ConnectionStrings__Accounts"),
        Environment.GetEnvironmentVariable("TwoFactor__Key"),
        BreachedPasswords.Web()).Run(action);
}
if (args is [var command, ..] && !command.StartsWith('-'))
{
    // Doesn't repeat what was typed, in case it was a password
    Console.Error.WriteLine("Unknown command. The commands are: clean-logs, add-staff, remove-staff, reset-password, reset-2fa");
    return 1;
}

var builder = WebApplication.CreateBuilder(args);
// ASP.NET prints each request's full address, which can hold a code or token
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
// Its messages can repeat part of the connection's settings. Replies.Failure prints
// what kind of error it was.
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
builder.Services.AddDbContext<StaffDb>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("App")));
builder.Services.AddScoped<SecurityLog>();
builder.Services.AddScoped<Sessions>();
builder.Services.AddHealthChecks();
builder.Services.AddRazorPages();
// Always Secure would stop the forms being made at http://127.0.0.1
builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);
// Made now. Made on first use, it would slow the first unknown username after a restart
builder.Services.AddSingleton(NobodysHash.Make());
builder.Services.AddSingleton(_ => new TwoFactorSecrets(builder.Configuration["TwoFactor:Key"]));
builder.Services.AddScoped<SignInTries>();
builder.Services.AddSingleton(_ => new VisitorAddress(builder.Configuration["Proxy:AddressHeader"]));
builder.Services.AddSingleton(services => new BotCheck(builder.Configuration["Turnstile:SiteKey"],
    builder.Configuration["Turnstile:SecretKey"], BotCheck.Web(), services.GetRequiredService<TimeProvider>()));

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        SetUp(options, "__Host-staff-session", Limits.SessionTime);
        options.Events.OnValidatePrincipal = CheckSession;
    })
    .AddCookie(CodeModel.PasswordPassed, options => SetUp(options, "__Host-staff-password", Limits.PasswordPassedTime));
// Everything is refused without a password and a code, even an address that doesn't
// exist, unless it is marked as open below or on its page
var signedIn = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireClaim("amr", "mfa").Build();
builder.Services.AddAuthorizationBuilder().SetDefaultPolicy(signedIn).SetFallbackPolicy(signedIn)
    // Only for the code page
    .AddPolicy(CodeModel.PasswordPassed, policy => policy
        .AddAuthenticationSchemes(CodeModel.PasswordPassed).RequireAuthenticatedUser());

var app = builder.Build();
// Stops now rather than at someone's first code. dotnet ef and clean-logs never get
// here, as they must work without these settings.
try
{
    app.Services.GetRequiredService<TwoFactorSecrets>();
    app.Services.GetRequiredService<VisitorAddress>();
    app.Services.GetRequiredService<BotCheck>();
}
catch (Refusal refusal)
{
    Console.Error.WriteLine(refusal.Message);
    return 1;
}
app.Use(Replies.AddHeaders);
// In every environment. In Development .NET adds a page that shows the form and the
// code, but this catches the error first.
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    ExceptionHandler = Replies.Failure,
    // .NET's own entry holds the whole error
    SuppressDiagnosticsCallback = _ => true,
});
app.UseStatusCodePages(status => Replies.Error(status.HttpContext));
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// Each file has its own route, so that the route list test sees it. UseStaticFiles
// would open the whole folder without one.
app.MapGet("/staff.css", (HttpResponse response) =>
{
    // Or Back shows the staff area after signing out, as Chrome keeps no-store pages too.
    // It must be here. The sign-out reply comes before the browser has kept the page, so
    // there it clears nothing. The next page's stylesheet comes just after.
    response.Headers["Clear-Site-Data"] = "\"cache\"";
    return Results.File("staff.css", "text/css");
}).AllowAnonymous();
foreach (var weight in new[] { 400, 500 })
{
    app.MapGet($"/fonts/poppins-{weight}.woff2", () => Results.File($"fonts/poppins-{weight}.woff2", "font/woff2")).AllowAnonymous();
}
app.MapHealthChecks("/health").AllowAnonymous();
app.MapRazorPages();

// Before it listens, so that no sign-in can come first
await Accounts.PractiseLookup(app.Services, app.Logger);
app.Run();
return 0;

// The cookie is genuine, so now ask whether its session has ended. Only a route marked as
// open does without, and there nobody counts as signed in. An address with no route is checked.
static async Task CheckSession(CookieValidatePrincipalContext context)
{
    var open = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null;
    var sessions = context.HttpContext.RequestServices.GetRequiredService<Sessions>();
    if (open || !await sessions.Use(context.Principal?.FindFirstValue(Sessions.Token))) context.RejectPrincipal();
}

// With __Host-, browsers refuse the cookie unless it is Secure and for this site alone
static void SetUp(CookieAuthenticationOptions options, string name, TimeSpan lasts)
{
    options.Cookie.Name = name;
    options.Cookie.Path = "/";
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.ExpireTimeSpan = lasts;
    options.SlidingExpiration = false;
    // The address asked for isn't carried along, as it can hold a token
    options.Events.OnRedirectToLogin = options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.Redirect("/sign-in");
        return Task.CompletedTask;
    };
}
