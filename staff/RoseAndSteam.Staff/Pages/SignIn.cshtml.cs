using Microsoft.AspNetCore.Authentication;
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
    public bool Failed { get; private set; }

    public async Task<IActionResult> OnPostAsync()
    {
        if (await ReadForm(Request) is not { } form) return BadRequest();

        var username = form["username"].ToString();
        var account = Accounts.IsUsername(username) ? await Accounts.Find(db, username) : null;
        // The password first, so an account with no code step takes as long as any other
        var right = IsRight(account, form["password"].ToString()) && account!.TwoFactorEnabled;

        // Before the answer, right or wrong, so if it fails both look the same
        await log.Write(SecurityEvent.PasswordChecked, right ? LogResult.Succeeded : LogResult.Failed, account);
        Failed = !right;
        if (Failed) return Page();
        await HttpContext.SignInAsync(CodeModel.PasswordPassed, CodeModel.AfterPassword(account!));
        return Redirect("/sign-in/code");
    }

    // Straight from the form, as .NET's usual way also reads the address, and turns a
    // password of spaces into nothing. null if it is broken or too big.
    public static async Task<IFormCollection?> ReadForm(HttpRequest request)
    {
        if (!request.HasFormContentType) return null;
        try { return await request.ReadFormAsync(); }
        catch (Exception error) when (error is InvalidDataException or IOException) { return null; }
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
