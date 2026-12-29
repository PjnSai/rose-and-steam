using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RoseAndSteam.Staff;

// Asks Have I Been Pwned whether a password is in a known breach, sending only the
// first five characters of its hash. If the answer isn't clear the password is refused.
public partial class BreachedPasswords(HttpMessageHandler web)
{
    // A plain client, as the ones .NET makes for an app print the address, which
    // holds those five characters
    public static HttpMessageHandler Web() => new SocketsHttpHandler { AllowAutoRedirect = false };

    public async Task Check(string password)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
        string[] rows;
        try
        {
            rows = await RowsFor(hash[..5]);
        }
        catch (Exception error)
        {
            throw new Refusal($"The breached password check didn't work ({error.GetType().Name}). Try again later.");
        }
        // Rows added as padding have a count of 0
        if (rows.Any(row => row.StartsWith(hash[5..], StringComparison.OrdinalIgnoreCase) && row[36..].Trim('0') != ""))
        {
            throw new Refusal("This password is known from a data breach. Choose another.");
        }
    }

    private async Task<string[]> RowsFor(string start)
    {
        using var client = new HttpClient(web, disposeHandler: false)
        {
            Timeout = Limits.BreachCheckTime,
            MaxResponseContentBufferSize = Limits.BreachCheckBytes,
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.pwnedpasswords.com/range/{start}");
        // Hides how many rows matched from anyone watching the size of the reply
        request.Headers.Add("Add-Padding", "true");
        request.Headers.Add("User-Agent", "staff-account-tool");

        using var response = await client.SendAsync(request);
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException();

        var rows = (await response.Content.ReadAsStringAsync()).TrimEnd().Split('\n', StringSplitOptions.TrimEntries);
        return rows.All(Row.IsMatch) ? rows : throw new InvalidDataException();
    }

    [GeneratedRegex(@"^[0-9A-Fa-f]{35}:[0-9]+\z")]
    private static partial Regex Row { get; }
}
