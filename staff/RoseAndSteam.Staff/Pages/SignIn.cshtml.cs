using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using RoseAndSteam.Staff.Data;

namespace RoseAndSteam.Staff.Pages;

// Checked when there is no such account, so that the answer takes as long
public record NobodysHash(string Value)
{
    public static NobodysHash Make() =>
        new(Passwords.Hasher.HashPassword(new IdentityUser(), Guid.NewGuid().ToString()));
}

[AllowAnonymous]
[RequestSizeLimit(Limits.SignInFormBytes)]
public class SignInModel(StaffDb db, SecurityLog log, NobodysHash nobody) : PageModel
{
    public bool? Accepted { get; private set; }

    public async Task<IActionResult> OnPostAsync()
    {
        // Straight from the form, as .NET's usual way also reads the address, and
        // turns a password of spaces into nothing
        IFormCollection form;
        if (!Request.HasFormContentType) return BadRequest();
        try { form = await Request.ReadFormAsync(); }
        // Broken, or too big
        catch (Exception error) when (error is InvalidDataException or IOException) { return BadRequest(); }

        var username = form["username"].ToString();
        var account = Accounts.IsUsername(username) ? await Accounts.Find(db, username) : null;
        var right = IsRight(account, form["password"].ToString());

        // Before the answer, right or wrong, so if it fails both look the same
        await log.Write(SecurityEvent.PasswordChecked, right ? LogResult.Succeeded : LogResult.Failed, account);
        Accepted = right;
        return Page();
    }

    private bool IsRight(IdentityUser? account, string typed)
    {
        string password;
        try { password = Passwords.Normalise(typed); }
        catch (Refusal) { return false; }

        var matches = Passwords.Hasher.VerifyHashedPassword(
            account ?? new(), account?.PasswordHash ?? nobody.Value, password) != PasswordVerificationResult.Failed;
        return matches && account?.PasswordHash is not null;
    }
}
