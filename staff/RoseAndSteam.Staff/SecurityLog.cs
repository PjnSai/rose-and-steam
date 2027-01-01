using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RoseAndSteam.Staff.Data;

namespace RoseAndSteam.Staff;

// Postgres keeps the same list, so a new event needs a migration too
public enum SecurityEvent
{
    AccountCreated,
    AccountRemoved,
    PasswordReset,
    TwoFactorReset,
    PasswordChecked,
    CodeChecked,
    RecoveryCodeChecked,
    SignedOut,
    AddressWaitStarted,
    CodesPaused,
    BotCheck,
    LogsCleaned,
}

public enum LogResult
{
    Succeeded,
    Failed,
    Unavailable,
}

// No entry, no action: write the entry in the same transaction as the action, and
// let the error through so that both are undone. Signing out is the exception.
public class SecurityLog(StaffDb db, ILogger<SecurityLog> output)
{
    // account is null for an unknown username, which must never be logged
    public async Task Write(SecurityEvent what, LogResult result, IdentityUser? account)
    {
        var (name, outcome) = (Code(what), Code(result));
        try
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO public.security_log (event, result, account_id) VALUES ({name}, {outcome}, {account?.Id})
                """);
        }
        catch
        {
            output.LogError("Security log entry not saved: {Event} {Result}", name, outcome);
            throw;
        }
    }

    // AccountCreated becomes account_created
    private static string Code<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());
}
