using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace RoseAndSteam.Staff;

public static class Passwords
{
    private static readonly string[] BakeryNames = ["roseandsteam", "rosesteam"];

    public static readonly PasswordHasher<IdentityUser> Hasher =
        new(Options.Create(new PasswordHasherOptions { IterationCount = Limits.PasswordHashRounds }));

    // An accent can be typed as one character or two, depending on the keyboard.
    // Do this before checking, hashing or comparing a password.
    public static string Normalise(string typed)
    {
        // Half an emoji, or what a terminal gives in place of something it couldn't
        // read, which would let a different password in
        if (typed.EnumerateRunes().Contains(Rune.ReplacementChar))
        {
            throw new Refusal("The password has characters that can't be read. Choose another.");
        }
        return typed.Normalize(NormalizationForm.FormC);
    }

    // password must already be normalised
    public static void Check(string password, string username)
    {
        if (password.EnumerateRunes().Count() is < Limits.ShortestPassword or > Limits.LongestPassword)
        {
            throw new Refusal($"A password is {Limits.ShortestPassword} to {Limits.LongestPassword} characters.");
        }
        if (IsOnlyAName(password, username))
        {
            throw new Refusal("The password is only a name with numbers or symbols. Choose another.");
        }
    }

    private static bool IsOnlyAName(string password, string username)
    {
        var (letters, name) = (Letters(password), Letters(username));
        if (letters == "") return name == "" && password.Contains(username);

        foreach (var known in BakeryNames) letters = letters.Replace(known, "");
        return letters == "" || (name != "" && letters.Replace(name, "") == "");
    }

    private static string Letters(string text) =>
        string.Concat(text.EnumerateRunes().Where(Rune.IsLetter).Select(Rune.ToLowerInvariant));
}
