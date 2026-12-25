using Microsoft.EntityFrameworkCore;
using RoseAndSteam.Staff.Data;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<StaffDb>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("App")));
builder.Services.AddHealthChecks();

var app = builder.Build();
app.MapHealthChecks("/health");

app.Run();
