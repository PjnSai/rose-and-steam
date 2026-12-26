using Microsoft.EntityFrameworkCore;
using RoseAndSteam.Staff;
using RoseAndSteam.Staff.Data;

if (args is ["clean-logs"]) return await CleanLogs.Run();
if (args is [var command, ..] && !command.StartsWith('-'))
{
    // Doesn't repeat what was typed, in case it was a password
    Console.Error.WriteLine("Unknown command. The only one is: clean-logs");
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
