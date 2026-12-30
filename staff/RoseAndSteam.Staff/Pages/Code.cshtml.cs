using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using RoseAndSteam.Staff.Data;

namespace RoseAndSteam.Staff.Pages;

[Authorize(Policy = PasswordPassed)]
[RequestSizeLimit(Limits.SignInFormBytes)]
public class CodeModel(StaffDb db, SecurityLog log, TwoFactorSecrets secrets, Sessions sessions, TimeProvider clock) : PageModel
{
    // Names both the first cookie and the rule that lets it open this page and no other
    public const string PasswordPassed = "password-passed";
    private const string Stamp = "stamp";

    public bool Failed { get; private set; }

    // What the first cookie holds
    public static ClaimsPrincipal AfterPassword(IdentityUser account) => new(new ClaimsIdentity(
        [new(ClaimTypes.NameIdentifier, account.Id), new(Stamp, account.SecurityStamp!)], PasswordPassed));

    public async Task<IActionResult> OnPostAsync()
    {
        if (await SignInModel.ReadForm(Request) is not { } form) return BadRequest();

        // The check, the record that the code is used, the log entry and the session are
        // saved together or not at all. An error anywhere undoes them all.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var account = await Lock(User.FindFirstValue(ClaimTypes.NameIdentifier));
        if (account is not { TwoFactorEnabled: true } || account.SecurityStamp != User.FindFirstValue(Stamp))
        {
            // Reset, removed or turned off since the password
            await HttpContext.SignOutAsync(PasswordPassed);
            return Redirect("/sign-in");
        }

        var recovery = form.ContainsKey("recovery-code");
        var right = recovery
            ? await UseRecoveryCode(account, form["recovery-code"].ToString())
            : await UseCode(account, form["code"].ToString());
        await log.Write(recovery ? SecurityEvent.RecoveryCodeChecked : SecurityEvent.CodeChecked,
            right ? LogResult.Succeeded : LogResult.Failed, account);
        var token = right ? await StartSession(account) : null;
        await transaction.CommitAsync();

        Failed = token is null;
        if (token is null) return Page();
        await HttpContext.SignOutAsync(PasswordPassed);
        await HttpContext.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(
            [new(ClaimTypes.NameIdentifier, account.Id), new(ClaimTypes.Name, account.UserName!), new("amr", "mfa"), new(Sessions.Token, token)],
            CookieAuthenticationDefaults.AuthenticationScheme)));
        return Redirect("/");
    }

    // Always a new one. The one this browser had, if any, is ended, as its cookie is
    // about to be replaced and nobody could sign it out.
    private async Task<string> StartSession(IdentityUser account)
    {
        var old = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (old.Principal?.FindFirstValue(Sessions.Token) is { } oldToken) await sessions.End(oldToken);
        return await sessions.Start(account);
    }

    // A second request for the same account waits here until the first has finished,
    // then reads what it saved. Nothing goes after the query, or EF would wrap it in another.
    private async Task<IdentityUser?> Lock(string? id) => (await db.Users.FromSql(
        $"""SELECT * FROM public."AspNetUsers" WHERE "Id" = {id} FOR UPDATE""").ToListAsync()).SingleOrDefault();

    private async Task<bool> UseCode(IdentityUser account, string typed)
    {
        var stored = await Token(account, TwoFactorSecrets.AuthenticatorKey);
        var lastUsed = db.Entry(account).Property<long>(StaffDb.LastCodeStep);
        var step = AuthenticatorCodes.Match(secrets.Decrypt(account.Id, stored.Value!),
            TwoFactorSecrets.WithoutGaps(typed), clock.GetUtcNow(), lastUsed.CurrentValue);
        if (step is null) return false;

        lastUsed.CurrentValue = step.Value;
        await db.SaveChangesAsync();
        return true;
    }

    private async Task<bool> UseRecoveryCode(IdentityUser account, string typed)
    {
        var stored = await Token(account, TwoFactorSecrets.RecoveryCodes);
        var left = stored.Value!.Split(';').ToList();
        if (!left.Remove(TwoFactorSecrets.Hash(TwoFactorSecrets.WithoutGaps(typed).ToUpperInvariant()))) return false;

        stored.Value = string.Join(';', left);
        await db.SaveChangesAsync();
        return true;
    }

    private Task<IdentityUserToken<string>> Token(IdentityUser account, string name) => db.UserTokens.SingleAsync(
        token => token.UserId == account.Id && token.LoginProvider == TwoFactorSecrets.Provider && token.Name == name);
}
