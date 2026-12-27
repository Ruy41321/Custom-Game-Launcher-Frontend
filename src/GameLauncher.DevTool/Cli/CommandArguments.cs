using GameLauncher.DevTool.Credentials;
using GameLauncher.DevTool.Operations;

namespace GameLauncher.DevTool.Cli;

/// <summary>What was typed, before anything is known about the command.</summary>
public sealed class CommandArguments
{
    public const string Json = "json";
    public const string Yes = "yes";
    public const string Config = "config";
    public const string Server = "server";
    public const string Help = "help";

    private static readonly string[] GlobalFlags = [Json, Yes, Help];
    private static readonly string[] GlobalValues = [Config, Server];

    public IReadOnlyList<string> Words { get; private init; } = [];

    public Dictionary<string, IReadOnlyList<string>> Options { get; private init; } = [];

    public bool Has(string name) => Options.ContainsKey(name);

    public string? Value(string name) =>
        Options.TryGetValue(name, out IReadOnlyList<string>? values) ? values[^1] : null;

    /// <param name="isFlag">Whether a name takes no value, or null when nobody knows the name.</param>
    public static CommandArguments Parse(
        IReadOnlyList<string> arguments, Func<IReadOnlyList<string>, string, bool?> isFlag)
    {
        // Before anything is echoed back: a token typed here is already in the shell's history,
        // and it must not reach an error message as well.
        if (arguments.Any(argument =>
            argument.Contains(ToolConnection.TokenPrefix, StringComparison.Ordinal)
            || argument.Split('=')[0] is "--token" or "--secret"))
        {
            throw new ToolException(
                ExitCode.Usage,
                "A token does not go on the command line, where the shell keeps it and other programs "
                + $"see it. Run `gldev login`, or set {ToolConnection.TokenVariable}. If a real one was "
                + "just typed, revoke it in the launcher and make another.");
        }

        List<string> words = [];
        Dictionary<string, List<string>> options = [];
        for (int index = 0; index < arguments.Count; index++)
        {
            string argument = arguments[index];
            if (argument == "-h")
            {
                argument = "--help";
            }

            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                words.Add(argument);
                continue;
            }

            int equals = argument.IndexOf('=', StringComparison.Ordinal);
            string name = equals < 0 ? argument[2..] : argument[2..equals];
            bool flag = GlobalFlags.Contains(name)
                || (!GlobalValues.Contains(name)
                    && (isFlag(words, name) ?? throw new ToolException(
                        ExitCode.Usage,
                        $"Unknown option --{name}. `gldev {string.Join(' ', words)} --help` lists them.")));

            string value;
            if (equals >= 0)
            {
                value = argument[(equals + 1)..];
            }
            else if (flag)
            {
                value = string.Empty;
            }
            else if (index + 1 < arguments.Count
                && !arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                value = arguments[++index];
            }
            else
            {
                throw new ToolException(ExitCode.Usage, $"--{name} needs a value.");
            }

            if (!options.TryGetValue(name, out List<string>? values))
            {
                options[name] = values = [];
            }

            values.Add(value);
        }

        return new CommandArguments
        {
            Words = words,
            Options = options.ToDictionary(
                pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value),
        };
    }

    /// <summary>What is left for the operation once the tool has taken its own.</summary>
    public Dictionary<string, IReadOnlyList<string>> ForOperation() => Options
        .Where(pair => !GlobalFlags.Contains(pair.Key) && !GlobalValues.Contains(pair.Key))
        .ToDictionary(pair => pair.Key, pair => pair.Value);

    public static Operation? FindOperation(IReadOnlyList<string> words) => words.Count switch
    {
        1 => OperationCatalogue.All.FirstOrDefault(item => item.Group.Length == 0 && item.Verb == words[0]),
        2 => OperationCatalogue.All.FirstOrDefault(item => item.Group == words[0] && item.Verb == words[1]),
        _ => null,
    };
}
