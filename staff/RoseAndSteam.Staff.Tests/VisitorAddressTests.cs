using System.Net;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// Whose tries are counted together, and which headers are believed. Needs no database.
public class VisitorAddressTests
{
    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7", true)]
    [InlineData("203.0.113.7", "203.0.113.8", false)]
    // An IPv4 address written as IPv6. As a /64 block, every one of them would be alike.
    [InlineData("203.0.113.7", "::ffff:203.0.113.7", true)]
    [InlineData("::ffff:203.0.113.7", "::ffff:203.0.113.8", false)]
    // One home has a whole /64 block. The next block is someone else's.
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff:ffff:ffff:ffff", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    [InlineData("2001:db8:1:2::1", "2001:db9:1:2::1", false)]
    public void OneVisitorIsOneAddressOrOneIpv6Block(string first, string second, bool same) =>
        Assert.Equal(same, Of("none", first) == Of("none", second));

    [Fact]
    public void WithNoneEveryHeaderIsIgnored() => Assert.Equal(Of("none", "203.0.113.7"), Of("none", "203.0.113.7",
        ("X-Forwarded-For", "198.51.100.1"), ("CF-Connecting-IP", "198.51.100.1"), ("X-Real-IP", "198.51.100.1"),
        ("True-Client-IP", "198.51.100.1"), ("Forwarded", "for=198.51.100.1"), ("none", "198.51.100.1")));

    [Fact]
    public void WithAHeaderNamedOnlyThatOneIsRead()
    {
        // The connection is the proxy's, the same for everyone
        Assert.Equal(Of("none", "198.51.100.1"), Of("CF-Connecting-IP", "10.0.0.1",
            ("cf-connecting-ip", "198.51.100.1"), ("X-Forwarded-For", "203.0.113.9")));
        Assert.Equal(Of("none", "2001:db8:1:2::5"), Of("CF-Connecting-IP", "10.0.0.1", ("CF-Connecting-IP", "2001:db8:1:2::1")));
    }

    // Falling back to the connection would put everyone in one shared wait
    [Theory]
    [InlineData]
    [InlineData("")]
    [InlineData("planted")]
    [InlineData("198.51.100.1, 203.0.113.9")]
    [InlineData("198.51.100.1:443")]
    [InlineData("198.51.100.1", "203.0.113.9")]
    [InlineData("7")]
    public void ANamedHeaderThatIsMissingOrOddIsAnErrorThatDoesNotRepeatIt(params string[] values)
    {
        var error = Assert.ThrowsAny<Exception>(() =>
            Of("CF-Connecting-IP", "10.0.0.1", [.. values.Select(value => ("CF-Connecting-IP", value))]));
        foreach (var value in values.Where(value => value.Length > 1)) Assert.DoesNotContain(value, error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("two words")]
    [InlineData("planted:")]
    public void TheSettingMustBeAHeaderNameOrNone(string? setting)
    {
        var refusal = Assert.Throws<Refusal>(() => new VisitorAddress(setting));
        Assert.StartsWith("Proxy__AddressHeader must be", refusal.Message);
        Assert.DoesNotContain("planted", refusal.Message);
    }

    private static string Of(string setting, string connection, params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse(connection) } };
        foreach (var (name, value) in headers) context.Request.Headers.Append(name, value);
        return new VisitorAddress(setting).Of(context);
    }
}
