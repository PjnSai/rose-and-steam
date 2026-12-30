using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace RoseAndSteam.Staff.Data;

// Wrong tries by one address, on one username, or at one account's codes (SignInTries)
[Table("sign_in_tries")]
[Index(nameof(LastAt))]
public class SignInCount
{
    // Scrambled, unless it is an account's ID
    [Key, Column("who")] public required string Who { get; init; }
    // New each time the count starts again, so a try taken back can't come off a later count
    [Column("batch")] public Guid Batch { get; init; }
    [Column("tries")] public int Tries { get; init; }
    [Column("last_at")] public DateTimeOffset LastAt { get; init; }
    [Column("wait_until")] public DateTimeOffset? WaitUntil { get; init; }
}
