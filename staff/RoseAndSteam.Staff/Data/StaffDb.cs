using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace RoseAndSteam.Staff.Data;

// IdentityUserContext rather than IdentityDbContext, as there is one staff role
public class StaffDb(DbContextOptions<StaffDb> options) : IdentityUserContext<IdentityUser>(options)
{
    // The 30 second slot of the last authenticator code used (AuthenticatorCodes)
    public const string LastCodeStep = "LastCodeStep";

    public DbSet<StaffSession> Sessions => Set<StaffSession>();
    public DbSet<SignInCount> SignInCounts => Set<SignInCount>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<IdentityUser>().Property<long>(LastCodeStep);
        // Removing an account removes its sessions
        model.Entity<StaffSession>().HasOne<IdentityUser>().WithMany().HasForeignKey(session => session.AccountId);
        SetByPostgres(model.Entity<SecurityLogEntry>());
        SetByPostgres(model.Entity<ChangeLogEntry>());
        model.Entity<ChangeLogEntry>().Property(entry => entry.AccountId).IsRequired();
    }

    private static void SetByPostgres<T>(EntityTypeBuilder<T> log) where T : LogEntry
    {
        log.Property(entry => entry.Id).UseIdentityAlwaysColumn();
        // Not now(), which is when the transaction began, so the app could choose it
        log.Property(entry => entry.At).HasDefaultValueSql("clock_timestamp()");
        // Not current_user, which inside the cleanup function is its owner
        log.Property(entry => entry.DbUser).HasDefaultValueSql("session_user");
    }
}

// Used only by the dotnet ef command, so migrations never run as the app's user
public class StaffDbForMigrations : IDesignTimeDbContextFactory<StaffDb>
{
    public StaffDb CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Migrations");
        return new StaffDb(new DbContextOptionsBuilder<StaffDb>().UseNpgsql(connection).Options);
    }
}
