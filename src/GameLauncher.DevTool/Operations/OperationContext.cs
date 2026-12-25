using System.Globalization;
using GameLauncher.Core.Api;
using GameLauncher.Core.Models;
using GameLauncher.Core.Publishing;
using GameLauncher.DevTool.Checks;
using GameLauncher.DevTool.Projects;

namespace GameLauncher.DevTool.Operations;

/// <summary>The clients an operation works through. All of them are the launcher's own.</summary>
public sealed record ToolServices(
    ICatalogApi Catalog,
    IPublishingApi Publishing,
    IPublisherApi Publisher,
    IDeveloperTokenApi Tokens,
    IServerCapabilityProvider Capabilities,
    IBuildPublisher Builds,
    BuildCheck Check);

/// <summary>The arguments of one call, whoever made it, over the project file's answers.</summary>
public sealed class OperationContext(
    ToolServices services,
    ProjectFile project,
    IReadOnlyDictionary<string, IReadOnlyList<string>> arguments,
    IProgress<PublishProgress>? progress = null)
{
    public ToolServices Services { get; } = services;

    public ProjectFile Project { get; } = project;

    public IProgress<PublishProgress>? Progress { get; } = progress;

    public bool Has(string name) => arguments.ContainsKey(name);

    /// <summary>Null when the argument is absent. Empty is a value: it is how a field is cleared.</summary>
    public string? Text(string name) =>
        arguments.TryGetValue(name, out IReadOnlyList<string>? values) ? values[^1] : null;

    public string Required(string name, string? fallback = null)
    {
        string? value = Text(name) ?? fallback;
        return string.IsNullOrWhiteSpace(value)
            ? throw new ToolException(ExitCode.Usage, $"{name} is needed.")
            : value;
    }

    public bool Flag(string name) => Text(name) switch
    {
        null => false,
        "" => true,
        { } text => bool.TryParse(text, out bool value)
            ? value
            : throw new ToolException(ExitCode.Usage, $"{name} is true or false, not {text}."),
    };

    public int? Number(string name) => Text(name) switch
    {
        null => null,
        { } text => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new ToolException(ExitCode.Usage, $"{name} is a number, not {text}."),
    };

    /// <summary>One empty value is an empty list, which clears a field.</summary>
    public IReadOnlyList<string>? List(string name) =>
        arguments.TryGetValue(name, out IReadOnlyList<string>? values)
            ?
            [
                .. values.SelectMany(value => value.Split(
                    ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
            ]
            : null;

    public T? Choice<T>(string name)
        where T : struct, Enum => Text(name) switch
        {
            null => null,
            { } text => Enum.TryParse(text, ignoreCase: true, out T value) && Enum.IsDefined(value)
                ? value
                : throw new ToolException(
                    ExitCode.Usage,
                    $"{name} is one of {string.Join(", ", Enum.GetNames<T>()).ToLowerInvariant()}, "
                    + $"not {text}."),
        };

    public DateOnly? Date(string name) => Text(name) switch
    {
        null => null,
        { } text => DateOnly.TryParseExact(
            text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly value)
            ? value
            : throw new ToolException(ExitCode.Usage, $"{name} is a date like 2026-12-31, not {text}."),
    };

    /// <summary>A path is relative to the project file, so that it means one thing anywhere.</summary>
    public string FullPath(string path) => Path.GetFullPath(path, Project.BaseDirectory);

    /// <summary>
    /// A text given directly or in a file, which is where a long one belongs. Null when neither.
    /// </summary>
    public async Task<string?> TextOrFileAsync(string name, CancellationToken cancellationToken)
    {
        string? file = Text(name + "-file");
        if (file is null)
        {
            return Text(name);
        }

        if (Has(name))
        {
            throw new ToolException(ExitCode.Usage, $"Give {name} or {name}-file, not both.");
        }

        return await File.ReadAllTextAsync(ExistingFile(file), cancellationToken).ConfigureAwait(false);
    }

    public string ExistingFile(string path)
    {
        string full = FullPath(path);
        return File.Exists(full)
            ? full
            : throw new ToolException(ExitCode.Usage, $"{full} does not exist.");
    }

    public string GameName => Required("game", Project.Game);

    public Task<GameDetail> GameAsync(CancellationToken cancellationToken) =>
        Services.Catalog.GetGameAsync(GameName, cancellationToken);

    /// <summary>By number, which is how people name one, or by id.</summary>
    public static GameVersion? FindVersion(GameDetail detail, string name) =>
        detail.Versions.FirstOrDefault(version =>
            string.Equals(version.Semver, name, StringComparison.OrdinalIgnoreCase)
            || version.Id == name);

    public GameVersion Version(GameDetail detail) =>
        FindVersion(detail, Required("version")) ?? throw new ToolException(
            ExitCode.NotFound, $"{detail.Game.Title} has no version {Text("version")}.");
}
