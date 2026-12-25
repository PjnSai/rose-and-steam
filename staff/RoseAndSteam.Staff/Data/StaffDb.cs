using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace RoseAndSteam.Staff.Data;

// IdentityUserContext rather than IdentityDbContext, as there is one staff role
public class StaffDb(DbContextOptions<StaffDb> options) : IdentityUserContext<IdentityUser>(options);

// Used only by the dotnet ef command, so migrations never run as the app's user
public class StaffDbForMigrations : IDesignTimeDbContextFactory<StaffDb>
{
    public StaffDb CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Migrations");
        return new StaffDb(new DbContextOptionsBuilder<StaffDb>().UseNpgsql(connection).Options);
    }
}
