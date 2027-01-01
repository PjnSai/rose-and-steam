using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace RoseAndSteam.Staff.Data;

[Table("staff_sessions")]
public class StaffSession
{
    // Not the token itself, so a copy of the table gives no way in
    [Key, Column("token_hash")] public required string TokenHash { get; init; }
    [Column("account_id")] public required string AccountId { get; init; }
    [Column("started_at")] public DateTimeOffset StartedAt { get; init; }
    [Column("last_used_at")] public DateTimeOffset LastUsedAt { get; init; }
}
