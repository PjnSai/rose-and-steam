using System.ComponentModel.DataAnnotations.Schema;

namespace RoseAndSteam.Staff.Data;

// The app may fill in only some of these columns. Postgres sets the rest and
// checks every value (the Logs migration).
public abstract class LogEntry
{
    [Column("id")] public long Id { get; init; }
    [Column("at")] public DateTimeOffset At { get; init; }
    [Column("db_user")] public required string DbUser { get; init; }
    // Not a foreign key, so an entry outlives its account
    [Column("account_id")] public string? AccountId { get; init; }
    [Column("account_name")] public string? AccountName { get; init; }
}

[Table("security_log")]
public class SecurityLogEntry : LogEntry
{
    [Column("event")] public required string Event { get; init; }
    [Column("result")] public required string Result { get; init; }
}

[Table("change_log")]
public class ChangeLogEntry : LogEntry
{
    [Column("action")] public required string Action { get; init; }
    [Column("item_type")] public required string ItemType { get; init; }
    [Column("item_id")] public required string ItemId { get; init; }
}
