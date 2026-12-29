using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

public class TwoFactorSecretsTests
{
    private const string Account = "account-1";
    private const string Secret = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    // Made for each run, so there is no key in the code
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);

    private static TwoFactorSecrets With(byte[] key) => new(Convert.ToBase64String(key));

    [Fact]
    public void ASecretComesBackForItsOwnAccountOnly()
    {
        var stored = With(Key).Encrypt(Account, Secret);

        Assert.DoesNotContain(Secret, stored);
        Assert.Equal(Secret, With(Key).Decrypt(Account, stored));
        Assert.ThrowsAny<CryptographicException>(() => With(Key).Decrypt("account-2", stored));
        Assert.ThrowsAny<CryptographicException>(() => With(RandomNumberGenerator.GetBytes(32)).Decrypt(Account, stored));
    }

    [Fact]
    public void TheSameSecretIsStoredDifferentlyEachTime()
    {
        var starts = Enumerable.Range(0, 100)
            .Select(_ => Convert.ToHexString(Convert.FromBase64String(With(Key).Encrypt(Account, Secret))[..12]));
        Assert.Equal(100, starts.Distinct().Count());
    }

    // Opened with .NET's AES-GCM alone: 12 bytes of nonce, the secret, 16 bytes of tag
    [Fact]
    public void ASecretIsStoredAsAes256Gcm()
    {
        var stored = Convert.FromBase64String(With(Key).Encrypt(Account, Secret));
        var opened = new byte[stored.Length - 12 - 16];

        using var aes = new AesGcm(Key, 16);
        aes.Decrypt(stored.AsSpan(0, 12), stored.AsSpan(12, opened.Length), stored.AsSpan(12 + opened.Length),
            opened, Encoding.UTF8.GetBytes(Account));

        Assert.Equal(Secret, Encoding.UTF8.GetString(opened));
    }

    [Fact]
    public void AChangeToAnyByteIsNoticed()
    {
        var stored = Convert.FromBase64String(With(Key).Encrypt(Account, Secret));
        for (var i = 0; i < stored.Length; i++)
        {
            var changed = stored.ToArray();
            changed[i] ^= 1;
            Assert.ThrowsAny<CryptographicException>(() => With(Key).Decrypt(Account, Convert.ToBase64String(changed)));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("AAAA")]
    public void AStoredValueThatIsNotASecretIsRefused(string stored) =>
        Assert.ThrowsAny<CryptographicException>(() => With(Key).Decrypt(Account, stored));

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(33)]
    public void AKeyThatIsNot32BytesIsRefused(int bytes) =>
        AssertKeyRefused(Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)));

    [Theory]
    [InlineData(null)]
    [InlineData("planted key that is not base64")]
    public void AMissingOrOddKeyIsRefusedWithoutRepeatingIt(string? key) => AssertKeyRefused(key);

    [Fact]
    public void AnAuthenticatorKeyIs32Base32Letters()
    {
        var keys = Enumerable.Range(0, 100).Select(_ => TwoFactorSecrets.NewKey()).ToArray();
        Assert.All(keys, key => Assert.Matches(@"^[A-Z2-7]{32}\z", key));
        Assert.Equal(100, keys.Distinct().Count());
    }

    // Identity's alphabet, with nothing that looks like something else
    [Fact]
    public void ThereAreTenRecoveryCodesOf24Characters()
    {
        var codes = TwoFactorSecrets.NewRecoveryCodes();
        Assert.Equal(10, codes.Distinct().Count());
        Assert.All(codes, code => Assert.Matches(@"^[23456789BCDFGHJKMNPQRTVWXY]{24}\z", code));
        Assert.Empty(codes.Intersect(TwoFactorSecrets.NewRecoveryCodes()));
    }

    // The published SHA-256 example for "abc"
    [Fact]
    public void ARecoveryCodeIsStoredAsSha256() =>
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", TwoFactorSecrets.Hash("abc"));

    [Theory]
    [InlineData("ABCDEFGH", ' ', "ABCD EFGH")]
    [InlineData("ABCDEFGHJKLM", '-', "ABCD-EFGH-JKLM")]
    [InlineData("ABCDE", '-', "ABCD-E")]
    public void SecretsAreShownInGroupsOfFour(string secret, char between, string shown) =>
        Assert.Equal(shown, TwoFactorSecrets.InGroups(secret, between));

    private static void AssertKeyRefused(string? key)
    {
        var refusal = Assert.Throws<Refusal>(() => new TwoFactorSecrets(key));
        Assert.Contains("TwoFactor__Key", refusal.Message);
        if (!string.IsNullOrEmpty(key)) Assert.DoesNotContain(key, refusal.ToString());
    }
}
