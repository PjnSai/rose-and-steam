using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace RoseAndSteam.Staff;

// How authenticator keys and recovery codes are made and stored. Identity would
// store both as they are. key is TwoFactor__Key, 32 random bytes in base64.
public class TwoFactorSecrets(string? key)
{
    // Where both are kept, under the names Identity's own store uses
    public const string Provider = "[AspNetUserStore]";
    public const string AuthenticatorKey = "AuthenticatorKey";
    public const string RecoveryCodes = "RecoveryCodes";

    public const string Base32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] key = Read(key);

    // The account's ID is part of the seal, so a secret copied to another account
    // can't be opened there
    public string Encrypt(string accountId, string secret)
    {
        var text = Encoding.UTF8.GetBytes(secret);
        var stored = new byte[NonceSize + text.Length + TagSize];
        var nonce = stored.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, text, stored.AsSpan(NonceSize, text.Length), stored.AsSpan(NonceSize + text.Length),
            Encoding.UTF8.GetBytes(accountId));
        return Convert.ToBase64String(stored);
    }

    // Throws CryptographicException if anything about it is wrong
    public string Decrypt(string accountId, string stored)
    {
        var bytes = new byte[stored.Length];
        if (!Convert.TryFromBase64String(stored, bytes, out var size) || size < NonceSize + TagSize)
        {
            throw new CryptographicException("The stored secret is damaged.");
        }
        var sealedText = bytes.AsSpan(NonceSize, size - NonceSize - TagSize);
        var text = new byte[sealedText.Length];

        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(bytes.AsSpan(0, NonceSize), sealedText, bytes.AsSpan(size - TagSize, TagSize), text,
            Encoding.UTF8.GetBytes(accountId));
        return Encoding.UTF8.GetString(text);
    }

    // Another key made from this one, so that there isn't a second to look after. Neither
    // it nor one for another purpose can be worked out from it.
    public byte[] KeyFor(string purpose) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 32, info: Encoding.UTF8.GetBytes(purpose));

    // 160 random bits in base32, which is what authenticator apps take
    public static string NewKey() => RandomNumberGenerator.GetString(Base32, 32);

    // The alphabet is Identity's. It has nothing that looks like something else.
    public static string[] NewRecoveryCodes() => [.. Enumerable.Range(0, Limits.RecoveryCodes)
        .Select(_ => RandomNumberGenerator.GetString("23456789BCDFGHJKMNPQRTVWXY", Limits.RecoveryCodeLength))];

    // A fast hash is enough, as the codes are random and too long to guess
    public static string Hash(string recoveryCode) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(recoveryCode)));

    public static string InGroups(string secret, char between) =>
        string.Join(between, secret.Chunk(4).Select(group => new string(group)));

    // Undoes InGroups, whatever kind of dash or space was typed
    public static string WithoutGaps(string typed) => string.Concat(
        typed.Where(letter => !char.IsWhiteSpace(letter) && char.GetUnicodeCategory(letter) != UnicodeCategory.DashPunctuation));

    private static byte[] Read(string? key)
    {
        var bytes = new byte[32];
        return Convert.TryFromBase64String(key ?? "", bytes, out var size) && size == bytes.Length
            ? bytes
            : throw new Refusal("TwoFactor__Key must be 32 random bytes in base64.");
    }
}
