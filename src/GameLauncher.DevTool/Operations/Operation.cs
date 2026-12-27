using GameLauncher.Core.Models;

namespace GameLauncher.DevTool.Operations;

public enum ParameterKind
{
    Text,
    Number,

    /// <summary>Present or not.</summary>
    Flag,

    /// <summary>Several values: repeated or separated by commas on the command line.</summary>
    List,

    /// <summary>A file or directory on this computer.</summary>
    Path,
}

public sealed record Parameter(string Name, ParameterKind Kind, string Description)
{
    public bool Required { get; init; }

    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>Taken from <c>gldev.json</c> when it is not given.</summary>
    public bool FromProject { get; init; }

    /// <summary>
    /// Only on the command line, where a person wrote it. An assistant takes the longer way,
    /// which has a yes in the middle.
    /// </summary>
    public bool CommandLineOnly { get; init; }
}

/// <summary>
/// What is about to change, in sentences somebody can say yes or no to.
/// </summary>
public sealed record OperationPlan(string Title, IReadOnlyList<string> Lines)
{
    public override string ToString() =>
        string.Join('\n', [Title, .. Lines.Select(line => "  - " + line)]);
}

/// <param name="Text">For a person.</param>
/// <param name="Data">The same answer for a program.</param>
public sealed record OperationResult(string Text, object? Data = null)
{
    public ExitCode ExitCode { get; init; } = ExitCode.Success;
}

/// <summary>
/// One thing a developer can do. The command line and the MCP server are both lists of these, so
/// neither can do anything the other cannot, and neither has its own way of doing it.
/// </summary>
public sealed record Operation
{
    /// <summary>Empty for the shortcuts: <c>gldev publish</c>.</summary>
    public string Group { get; init; } = string.Empty;

    public required string Verb { get; init; }

    public required string Summary { get; init; }

    /// <summary>What the token needs. The server is the one that enforces it.</summary>
    public IReadOnlyList<string> Scopes { get; init; } = [TokenScopes.Read];

    /// <summary>And one of these, where the server decides on the row which one it takes.</summary>
    public IReadOnlyList<string> AnyScopeOf { get; init; } = [];

    public IReadOnlyList<Parameter> Parameters { get; init; } = [];

    /// <summary>True when nothing on the server changes.</summary>
    public bool ReadOnly { get; init; }

    /// <summary>May take minutes, and reports how far it is.</summary>
    public bool Slow { get; init; }

    /// <summary>
    /// What this will change for players or destroy, or null when it does neither. Anything other
    /// than null needs a yes first.
    /// </summary>
    public Func<OperationContext, CancellationToken, Task<OperationPlan?>>? Plan { get; init; }

    public required Func<OperationContext, CancellationToken, Task<OperationResult>> Run { get; init; }

    public bool AllowedBy(DeveloperToken token) =>
        Scopes.All(token.Allows) && (AnyScopeOf.Count == 0 || AnyScopeOf.Any(token.Allows));

    public string CommandName => Group.Length == 0 ? Verb : $"{Group} {Verb}";

    public string ToolName =>
        (Group.Length == 0 ? Verb : $"{Group}_{Verb}").Replace('-', '_');
}
