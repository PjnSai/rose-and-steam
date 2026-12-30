using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace RoseAndSteam.Staff;

// Whose tries are counted together. header is Proxy__AddressHeader: which header the
// host's proxy puts the visitor's address in, or "none" where there is no proxy.
public partial class VisitorAddress(string? header)
{
    // No default, as behind a proxy "none" would put everyone in one shared wait
    private readonly string header = header is not null && HeaderName.IsMatch(header)
        ? header
        : throw new Refusal("Proxy__AddressHeader must be the name of the header the host's proxy puts the visitor's address in, or \"none\".");

    // Any other address header is ignored, as visitors can send their own
    public string Of(HttpContext context)
    {
        if (header == "none")
        {
            // Every network connection has one. The test server has no network.
            return Shared(context.Connection.RemoteIpAddress ?? IPAddress.Loopback);
        }
        // Not the connection's instead, which is the proxy's, so everyone's
        return context.Request.Headers[header] is [{ } only] && IPAddress.TryParse(only, out var address) && only.Contains(Separator(address))
            ? Shared(address)
            : throw new NoVisitorAddressException();
    }

    // Plain numbers count as addresses too, so look for what a written one has
    private static char Separator(IPAddress address) => address.AddressFamily == AddressFamily.InterNetwork ? '.' : ':';

    private static string Shared(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        // One connection usually has a whole /64 block, too many addresses to count each
        return address.AddressFamily == AddressFamily.InterNetwork
            ? address.ToString()
            : $"{Convert.ToHexString(address.GetAddressBytes(), 0, Limits.Ipv6BlockBytes)}/{Limits.Ipv6BlockBytes * 8}";
    }

    [GeneratedRegex(@"^[A-Za-z0-9-]+\z")]
    private static partial Regex HeaderName { get; }
}

// The output shows only an error's name, so the name says what to look at
public class NoVisitorAddressException() : Exception("The header named in Proxy__AddressHeader didn't hold one address.");
