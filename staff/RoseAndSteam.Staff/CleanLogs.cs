using Npgsql;

namespace RoseAndSteam.Staff;

// The limits, 90 days and 1 year, are in the database function, so whoever runs
// this can't change them
public static class CleanLogs
{
    public static async Task<int> Run()
    {
        try
        {
            await using var connection = new NpgsqlConnection(
                Environment.GetEnvironmentVariable("ConnectionStrings__Cleanup"));
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "SELECT security_removed, changes_removed FROM public.clean_logs()", connection);
            await using var removed = await command.ExecuteReaderAsync();
            await removed.ReadAsync();
            Console.WriteLine(
                $"Removed {removed.GetInt64(0)} from the security log and {removed.GetInt64(1)} from the change log.");
            return 0;
        }
        catch (Exception error)
        {
            // Not the message, as one about the settings can repeat part of the password
            var reason = error is PostgresException refused ? refused.SqlState : error.GetType().Name;
            Console.Error.WriteLine($"The logs were not cleaned ({reason}). Check ConnectionStrings__Cleanup.");
            return 1;
        }
    }
}
