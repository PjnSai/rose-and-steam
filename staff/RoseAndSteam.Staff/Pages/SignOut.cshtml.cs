using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace RoseAndSteam.Staff.Pages;

[RequestSizeLimit(Limits.SignInFormBytes)]
public class SignOutModel(Sessions sessions, SecurityLog log) : PageModel
{
    // Another site can make a browser open a link, so only the form signs out
    public IActionResult OnGet() => Redirect("/");

    public async Task<IActionResult> OnPostAsync()
    {
        // Ended before anything else. An error here gives the error page and keeps the
        // cookie, so nobody is told they are signed out when they aren't.
        var ended = await sessions.End(User.FindFirstValue(Sessions.Token)!);
        await HttpContext.SignOutAsync();
        if (ended)
        {
            var account = new IdentityUser { Id = User.FindFirstValue(ClaimTypes.NameIdentifier)! };
            try { await log.Write(SecurityEvent.SignedOut, LogResult.Succeeded, account); }
            // The log has printed that it failed. Signing out must work without it.
            catch (Exception) { }
        }
        return Redirect("/sign-in");
    }
}
