using System.Text;

namespace GameLauncher.DevTool.Cli;

/// <summary>The terminal, or whatever stands in for it.</summary>
public interface IToolConsole
{
    TextWriter Output { get; }

    TextWriter Messages { get; }

    /// <summary>Whether somebody is there to answer a question.</summary>
    bool Interactive { get; }

    /// <summary>Whether what is written to <see cref="Messages"/> is seen as it is written.</summary>
    bool ShowsProgress { get; }

    string? ReadLine();

    /// <summary>A line that is not shown as it is typed.</summary>
    string? ReadSecret();
}

public sealed class SystemConsole : IToolConsole
{
    public TextWriter Output => Console.Out;

    public TextWriter Messages => Console.Error;

    public bool Interactive => !Console.IsInputRedirected && !Console.IsErrorRedirected;

    public bool ShowsProgress => !Console.IsErrorRedirected;

    public string? ReadLine() => Console.ReadLine();

    public string? ReadSecret()
    {
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine();
        }

        StringBuilder typed = new();
        while (true)
        {
            ConsoleKeyInfo key = Console.ReadKey(intercept: true);
            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    Console.Error.WriteLine();
                    return typed.ToString();
                case ConsoleKey.Backspace when typed.Length > 0:
                    typed.Length--;
                    break;
                default:
                    if (!char.IsControl(key.KeyChar))
                    {
                        typed.Append(key.KeyChar);
                    }

                    break;
            }
        }
    }
}
