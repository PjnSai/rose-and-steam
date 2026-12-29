using Microsoft.EntityFrameworkCore;
using RoseAndSteam.Staff;
using RoseAndSteam.Staff.Data;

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
builder.Services.AddDbContext<StaffDb>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("App")));
builder.Services.AddScoped<SecurityLog>();
builder.Services.AddHealthChecks();

var app = builder.Build();
app.MapHealthChecks("/health");

app.Run();
return 0;
