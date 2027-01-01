using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace RoseAndSteam.Staff.Tests;

// Poppins, as docs/ui-design.md asks, from our own site. Needs no database.
public class FontTests(WebApplicationFactory<Program> app) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly string[] Fonts = ["/fonts/poppins-400.woff2", "/fonts/poppins-500.woff2"];

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EachFontIsSentAsAFont()
    {
        using var client = app.CreateClient();
        foreach (var font in Fonts)
        {
            using var response = await client.GetAsync(font, Cancel);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("font/woff2", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("wOF2"u8.ToArray(), (await response.Content.ReadAsByteArrayAsync(Cancel))[..4]);
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        }
    }

    // Asked for before the page is drawn, and never swapped in afterwards, so text can't
    // move. The error page has its own HTML.
    [Fact]
    public async Task EveryKindOfPageAsksForTheFontsEarlyAndAllowsNoOthers()
    {
        using var client = app.CreateClient();
        using var page = await client.GetAsync("/sign-in", Cancel);
        using var notAForm = new StringContent("") { Headers = { ContentType = new MediaTypeHeaderValue("text/plain") } };
        using var error = await client.PostAsync("/sign-in", notAForm, Cancel);
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.BadRequest), (page.StatusCode, error.StatusCode));

        foreach (var response in new[] { page, error })
        {
            var head = (await response.Content.ReadAsStringAsync(Cancel)).Split("</head>")[0];
            foreach (var font in Fonts)
            {
                // Without crossorigin the browser would throw it away and ask again
                Assert.Contains($"<link rel=\"preload\" href=\"{font}\" as=\"font\" type=\"font/woff2\" crossorigin>", head);
            }
            Assert.Contains("font-src 'self';", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        }
    }

    [Fact]
    public async Task TheStylesheetUsesBothFontsAndNeverSwapsThemInLate()
    {
        using var client = app.CreateClient();
        var faces = (await client.GetStringAsync("/staff.css", Cancel)).Split("@font-face")[1..].Select(face => face.Split('}')[0]).ToArray();

        Assert.Equal(Fonts.Length, faces.Length);
        foreach (var (face, font) in faces.Zip(Fonts))
        {
            Assert.Contains($"url(\"{font}\")", face);
            Assert.Contains($"font-weight: {font.Split('-', '.')[1]};", face);
            Assert.Contains("font-display: optional;", face);
        }
        Assert.Contains("font-family: Poppins, sans-serif;", await client.GetStringAsync("/staff.css", Cancel));
    }
}
