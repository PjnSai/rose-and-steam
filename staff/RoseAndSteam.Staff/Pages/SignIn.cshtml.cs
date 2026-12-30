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
public class SignInModel(StaffDb db, SecurityLog log, NobodysHash nobody, SignInTries tries, VisitorAddress address, BotCheck bot) : PageModel
{
    public bool Failed { get; private set; }
    public bool AskForBotCheck { get; private set; }
    public bool ShowBotCheck { get; private set; }
    public string SiteKey => bot.SiteKey;

    public async Task<IActionResult> OnPostAsync()
    {
        if (await ReadForm(Request) is not { } form) return BadRequest();

        var username = form["username"].ToString();
        var visitor = tries.Address(address.Of(HttpContext));
        var account = Accounts.IsUsername(username) ? await Accounts.Find(db, username) : null;

        var byAddress = await tries.Take(visitor);
        if (!byAddress.Allowed)
        {
            // Worked out and ignored, so the answer takes as long as any other (SEC-3)
            IsRight(account, form["password"].ToString());
            return Refuse(await tries.Failures(username));
        }
        var onUsername = await tries.Take(tries.Username(username));
        if (onUsername.Count > Limits.FailuresBeforeBotCheck
            && await BotCheckRefuses(form[BotCheck.Field].ToString(), account, byAddress, onUsername)) return AskAgain();

        // The password first, so an account with no code step takes as long as any other
        var right = IsRight(account, form["password"].ToString()) && account!.TwoFactorEnabled;

        // Before the answer, right or wrong, so if it fails both look the same
        await log.Write(SecurityEvent.PasswordChecked, right ? LogResult.Succeeded : LogResult.Failed, account);
        if (!right)
        {
            await LogWait(byAddress, account);
            return Refuse(onUsername.Count);
        }
        await tries.GiveBack(byAddress);
        await tries.GiveBack(onUsername);
        await HttpContext.SignInAsync(CodeModel.PasswordPassed, CodeModel.AfterPassword(account!));
        return Redirect("/sign-in/code");
    }

    // Whether it stops this try, before the password is looked at
    private async Task<bool> BotCheckRefuses(string token, IdentityUser? account, SignInTries.Try byAddress, SignInTries.Try onUsername)
    {
        switch (await bot.Check(token))
        {
            case BotAnswer.Passed: return false;
            case BotAnswer.Down:
                // It is down for everyone, so the entry names nobody
                await bot.LogOutage(() => log.Write(SecurityEvent.BotCheck, LogResult.Unavailable, null));
                return false;
            case BotAnswer.Missing:
                // Only being asked for it is not a wrong try
                await tries.GiveBack(onUsername);
                await tries.GiveBack(byAddress);
                return true;
            default:
                // Stays counted for the address, whose wait then stops the calls and entries
                await tries.GiveBack(onUsername);
                await log.Write(SecurityEvent.BotCheck, LogResult.Failed, account);
                await LogWait(byAddress, account);
                return true;
        }
    }

    private async Task LogWait(SignInTries.Try byAddress, IdentityUser? account)
    {
        if (byAddress.StartedWait) await log.Write(SecurityEvent.AddressWaitStarted, LogResult.Succeeded, account);
    }

    private PageResult Refuse(int failures)
    {
        Failed = true;
        return failures >= Limits.FailuresBeforeBotCheck ? WithBotCheck() : Page();
    }

    private PageResult AskAgain()
    {
        AskForBotCheck = true;
        return WithBotCheck();
    }

    private PageResult WithBotCheck()
    {
        ShowBotCheck = true;
        Replies.AllowBotCheck(HttpContext);
        return Page();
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
