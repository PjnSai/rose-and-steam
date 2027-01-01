using System.Buffers.Binary;
using Microsoft.AspNetCore.Identity;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

public class PasswordTests
{
    private const string Username = "mei";

    [Fact]
    public void AnAccentTypedAsTwoCharactersBecomesOne() =>
        Assert.Equal("caf\u00e9", Passwords.Normalise("cafe\u0301"));

    // The last is what a terminal gives in place of something it couldn't read. Not a
    // Theory, as an attribute can't hold half an emoji.
    [Fact]
    public void AnUnreadableCharacterIsRefusedWithoutRepeatingIt()
    {
        foreach (var unreadable in new[] { '\ud83c', '\udf82', '\ufffd' })
        {
            foreach (var typed in new[] { $"planted password {unreadable}", $"{unreadable} planted password" })
            {
                var refusal = Assert.Throws<Refusal>(() => Passwords.Normalise(typed));
                Assert.Contains("can't be read", refusal.Message);
                Assert.DoesNotContain("planted", refusal.ToString());
            }
        }
    }

    // Each of these is one code point, but one, one and two C# characters
    [Theory]
    [InlineData("x")]
    [InlineData("生")]
    [InlineData("🎂")]
    public void ALengthOf15To128CodePointsIsAllowed(string character)
    {
        string Repeat(int times) => string.Concat(Enumerable.Repeat(character, times));

        Assert.Throws<Refusal>(() => Passwords.Check(Repeat(14), Username));
        Passwords.Check(Repeat(15), Username);
        Passwords.Check(Repeat(128), Username);
        Assert.Throws<Refusal>(() => Passwords.Check(Repeat(129), Username));
    }

    [Theory]
    [InlineData("correct horse battery")]
    [InlineData("crème brûlée au thé")]
    [InlineData("  spaces at both ends  ")]
    [InlineData("!?!?!?!?!?!?!?!?")]
    [InlineData("mei likes red bean buns")]
    [InlineData("rose gardens and steam trains")]
    public void AnyKindOfCharacterIsAllowed(string password) => Passwords.Check(password, Username);

    [Theory]
    [InlineData("mei", "mei123456789012")]
    [InlineData("mei", "2026!!MEI!!2026!!")]
    [InlineData("mei", "MeiMeiMeiMei 123")]
    [InlineData("mei", "Rose & Steam 2026")]
    [InlineData("mei", "roseandsteam123!")]
    [InlineData("mei", "Rose and Steam!")]
    [InlineData("mei", "mei@rose&steam 1")]
    [InlineData("mei.lin", "meilin123456789")]
    [InlineData("mei.lin", "Mei-Lin-2026-2026")]
    [InlineData("mei99", "mei123456789012")]
    [InlineData("2026", "2026!!!!!!!!!!!!")]
    [InlineData("...", "...............1")]
    public void OnlyANameWithNumbersAndSymbolsIsRefused(string username, string password)
    {
        var refusal = Assert.Throws<Refusal>(() => Passwords.Check(password, username));
        Assert.DoesNotContain(password, refusal.ToString());
    }

    // The layout is Identity's version 3: 1, then the method (2 is HMAC-SHA512) and the rounds
    [Fact]
    public void AHashUsesSha512With220000Rounds()
    {
        var hash = Passwords.Hasher.HashPassword(new IdentityUser(), "correct horse battery");
        var bytes = Convert.FromBase64String(hash);

        Assert.Equal(1, bytes[0]);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(1)));
        Assert.Equal(220_000u, BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(5)));
        Assert.NotEqual(hash, Passwords.Hasher.HashPassword(new IdentityUser(), "correct horse battery"));
    }

    [Fact]
    public void OnlyTheRightPasswordMatchesItsHash()
    {
        var hash = Passwords.Hasher.HashPassword(new IdentityUser(), "crème brûlée 生日🎂");

        Assert.Equal(PasswordVerificationResult.Success,
            Passwords.Hasher.VerifyHashedPassword(new IdentityUser(), hash, "crème brûlée 生日🎂"));
        Assert.Equal(PasswordVerificationResult.Failed,
            Passwords.Hasher.VerifyHashedPassword(new IdentityUser(), hash, "creme brulee 生日🎂"));
    }
}
