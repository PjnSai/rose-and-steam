using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace RoseAndSteam.Staff;

public static class Replies
{
    private const string ContentPolicy = "Content-Security-Policy";
    private const string BotCheckShown = "bot-check-shown";

    // The public site's, in web/public/_headers, but stricter: no scripts or pictures
    private static readonly Dictionary<string, string> Headers = new()
    {
        [ContentPolicy] = "default-src 'none'; style-src 'self'; font-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'",
        ["X-Robots-Tag"] = "noindex, nofollow",
        ["Strict-Transport-Security"] = "max-age=31536000",
        ["X-Content-Type-Options"] = "nosniff",
        ["Referrer-Policy"] = "same-origin",
        ["X-Frame-Options"] = "DENY",
        ["Cross-Origin-Opener-Policy"] = "same-origin",
        ["Cross-Origin-Resource-Policy"] = "same-origin",
        ["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()",
        ["Cache-Control"] = "no-store",
    };

    public static Task AddHeaders(HttpContext context, RequestDelegate next)
    {
        // At the last moment, as an error clears any set earlier
        context.Response.OnStarting(() =>
        {
            foreach (var (name, value) in Headers) context.Response.Headers[name] = value;
            if (context.Items.ContainsKey(BotCheckShown))
            {
                context.Response.Headers[ContentPolicy] = Headers[ContentPolicy].Replace("base-uri",
                    "script-src https://challenges.cloudflare.com; frame-src https://challenges.cloudflare.com; base-uri");
            }
            return Task.CompletedTask;
        });
        return next(context);
    }

    // Lets this one reply load Cloudflare's script and frame
    public static void AllowBotCheck(HttpContext context) => context.Items[BotCheckShown] = true;

    public static Task Failure(HttpContext context)
    {
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Replies)).LogError(
            "A request failed: {Error}", KindOf(context.Features.Get<IExceptionHandlerFeature>()?.Error));
        return Error(context);
    }

    // Not the message, which can repeat a setting or what was typed
    public static string KindOf(Exception? error)
    {
        var cause = error?.GetBaseException();
        return $"{cause?.GetType()} {(cause as PostgresException)?.SqlState}".Trim();
    }

    // For every error. It is fixed text, so it can't repeat what was typed or say what
    // went wrong inside, and it can't fail itself.
    public static Task Error(HttpContext context)
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        return context.Response.WriteAsync("""
            <!DOCTYPE html>
            <html lang="en-GB">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width">
              <title>That didn't work - Rose &amp; Steam staff</title>
              <link rel="preload" href="/fonts/poppins-400.woff2" as="font" type="font/woff2" crossorigin>
              <link rel="preload" href="/fonts/poppins-500.woff2" as="font" type="font/woff2" crossorigin>
              <link rel="stylesheet" href="/staff.css">
            </head>
            <body>
              <main>
                <h1>That didn't work.</h1>
                <p>Nothing was changed. Wait a moment, then <a href="/sign-in">go to sign-in</a> and try again.</p>
              </main>
            </body>
            </html>
            """);
    }
}
