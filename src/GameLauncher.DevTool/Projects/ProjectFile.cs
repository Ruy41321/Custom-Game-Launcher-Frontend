using System.Text.Json;
using System.Text.Json.Serialization;
using GameLauncher.Core.Models;
using GameLauncher.Infrastructure.Configuration;

namespace GameLauncher.DevTool.Projects;

/// <summary>
/// <c>gldev.json</c>: what does not change from one release of a game to the next. It is meant to
/// be committed beside the game, so it holds no secret and has no field for one.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProjectFile
{
    public const string FileName = "gldev.json";

    /// <summary>The game's slug or id.</summary>
    public string? Game { get; init; }

    /// <summary>The finished build, relative to this file.</summary>
    public string? Directory { get; init; }

    /// <summary>Relative to <see cref="Directory"/>. The APK, for Android.</summary>
    public string? Executable { get; init; }

    public GamePlatform? Platform { get; init; }

    public BuildArchitecture? Architecture { get; init; }

    public string? LaunchArgs { get; init; }

    /// <summary>Where the file is, which is what its paths are relative to.</summary>
    [JsonIgnore]
    public string BaseDirectory { get; init; } = Environment.CurrentDirectory;

    /// <summary>
    /// The file at <paramref name="path"/>, which may name its directory. With no path, the one in
    /// the working directory, or an empty project when there is none.
    /// </summary>
    public static ProjectFile Load(string? path)
    {
        string file = Path.GetFullPath(path ?? FileName);
        if (System.IO.Directory.Exists(file))
        {
            file = Path.Combine(file, FileName);
        }

        if (!File.Exists(file))
        {
            return path is null
                ? new ProjectFile()
                : throw new ToolException(ExitCode.Usage, $"{file} does not exist.");
        }

        try
        {
            ProjectFile project = JsonSerializer.Deserialize<ProjectFile>(
                File.ReadAllText(file), LauncherJsonSerializer.Options) ?? new();
            return project with { BaseDirectory = Path.GetDirectoryName(file)! };
        }
        catch (JsonException exception)
        {
            throw new ToolException(
                ExitCode.Usage,
                $"{file} is not a valid {FileName}: {exception.Message} It takes game, directory, "
                + "executable, platform, architecture and launchArgs. A token never goes in it.",
                exception);
        }
    }

    public void Save(string file) =>
        File.WriteAllText(
            file, JsonSerializer.Serialize(this, LauncherJsonSerializer.Options) + "\n");
}
