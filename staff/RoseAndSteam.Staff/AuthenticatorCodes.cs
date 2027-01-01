using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace RoseAndSteam.Staff;

// The codes an authenticator app shows (RFC 6238). Identity has a checker, but it
// doesn't say which 30 seconds a code was for, which is needed to refuse it a second time.
public static class AuthenticatorCodes
{
    // step counts the 30 second slots since 1970
    public static string At(string key, long step)
    {
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(FromBase32(key), counter);
        // The hash's last four bits say which four bytes to use
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0xf)) & int.MaxValue;
        return (number % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    // The slot a code is for, or null if it is wrong, too old or already used
    public static long? Match(string key, string typed, DateTimeOffset now, long lastUsed)
    {
        var current = now.ToUnixTimeSeconds() / Limits.CodeSeconds;
        long? found = null;
        // Goes on to the end, so if two slots share a code neither can be used again
        for (var step = current - Limits.CodeSlotsEitherSide; step <= current + Limits.CodeSlotsEitherSide; step++)
        {
            var right = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(At(key, step)), Encoding.UTF8.GetBytes(typed));
            if (right && step > lastUsed) found = step;
        }
        return found;
    }

    // Each letter is five bits
    private static byte[] FromBase32(string key)
    {
        var bytes = new byte[key.Length * 5 / 8];
        for (var bit = 0; bit < bytes.Length * 8; bit++)
        {
            var letter = TwoFactorSecrets.Base32.IndexOf(key[bit / 5], StringComparison.Ordinal);
            if ((letter >> (4 - bit % 5) & 1) == 1) bytes[bit / 8] |= (byte)(0x80 >> bit % 8);
        }
        return bytes;
    }
}
