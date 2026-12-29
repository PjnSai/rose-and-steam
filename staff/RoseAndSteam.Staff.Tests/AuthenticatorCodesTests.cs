using Xunit;

namespace RoseAndSteam.Staff.Tests;

public class AuthenticatorCodesTests
{
    // "12345678901234567890", the key in RFC 6238's examples, in base32
    private const string Rfc6238Example = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    // The SHA-1 rows of the table in RFC 6238's appendix B. It shows eight digits, and
    // a six-digit code is the last six of them.
    [Theory]
    [InlineData(59, "94287082")]
    [InlineData(1111111109, "07081804")]
    [InlineData(1111111111, "14050471")]
    [InlineData(1234567890, "89005924")]
    [InlineData(2000000000, "69279037")]
    [InlineData(20000000000, "65353130")]
    public void TheCodesAreTheOnesInTheStandard(long seconds, string published)
    {
        var time = DateTimeOffset.FromUnixTimeSeconds(seconds);
        Assert.Equal(published[2..], AuthenticatorCodes.At(Rfc6238Example, seconds / 30));
        Assert.Equal(seconds / 30, AuthenticatorCodes.Match(Rfc6238Example, published[2..], time, lastUsed: 0));
    }

    // Every letter of base32. The codes are from Python's own base32 and HMAC.
    [Theory]
    [InlineData(0, "081962")]
    [InlineData(1, "408553")]
    [InlineData(59000000, "276698")]
    public void EveryLetterOfAKeyIsRead(long step, string code) =>
        Assert.Equal(code, AuthenticatorCodes.At("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567", step));

    // Both ends of a slot, as a code must last all of it and no longer
    [Theory]
    [InlineData(-2, false)]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void OneSlotEitherSideIsAccepted(int away, bool accepted)
    {
        const long now = 59_000_000;
        var code = AuthenticatorCodes.At(Rfc6238Example, now + away);
        foreach (var seconds in new[] { 0, 29 })
        {
            var time = DateTimeOffset.FromUnixTimeSeconds(now * 30 + seconds);
            Assert.Equal(accepted ? now + away : null, AuthenticatorCodes.Match(Rfc6238Example, code, time, lastUsed: 0));
        }
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void ASlotAtOrBeforeTheLastUsedIsRefused(int lastUsed, bool accepted)
    {
        const long now = 59_000_000;
        var found = AuthenticatorCodes.Match(
            Rfc6238Example, AuthenticatorCodes.At(Rfc6238Example, now), DateTimeOffset.FromUnixTimeSeconds(now * 30), now + lastUsed);
        Assert.Equal(accepted ? now : null, found);
    }

    // Two slots side by side with the same code, found by search. If the earlier one were
    // marked as used, the same six digits would work again.
    [Fact]
    public void ACodeSharedByTwoSlotsIsForTheLaterOne()
    {
        const long later = 59_061_241;
        foreach (var step in new[] { later - 1, later })
        {
            Assert.Equal("963181", AuthenticatorCodes.At(Rfc6238Example, step));
            Assert.Equal(later, AuthenticatorCodes.Match(Rfc6238Example, "963181", DateTimeOffset.FromUnixTimeSeconds(step * 30), lastUsed: 0));
        }
    }
}
