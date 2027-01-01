using System.Text;

namespace RoseAndSteam.Staff;

public interface ITerminal
{
    bool IsReal { get; }
    // null if there is nothing more to read
    string? Ask(string question);
    string? AskHidden(string question);
    void Say(string text);
    void Complain(string text);
}

public class ConsoleTerminal : ITerminal
{
    // Otherwise a password could come from a file, or the new codes go into one
    public bool IsReal => !Console.IsInputRedirected && !Console.IsOutputRedirected;

    public string? Ask(string question)
    {
        Console.Write($"{question}: ");
        return Console.ReadLine();
    }

    public string? AskHidden(string question)
    {
        Console.Write($"{question} (hidden): ");
        var typed = new StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } pressed)
        {
            if (pressed.Key == ConsoleKey.Backspace) RemoveLast(typed);
            // Arrows and other keys that aren't characters
            else if (pressed.KeyChar != '\0') typed.Append(pressed.KeyChar);
        }
        Console.WriteLine();
        return typed.ToString();
    }

    public void Say(string text) => Console.WriteLine(text);
    public void Complain(string text) => Console.Error.WriteLine(text);

    // An emoji arrives as two halves
    private static void RemoveLast(StringBuilder typed)
    {
        if (typed.Length == 0) return;
        var isPair = typed.Length > 1 && char.IsSurrogatePair(typed[^2], typed[^1]);
        typed.Length -= isPair ? 2 : 1;
    }
}
