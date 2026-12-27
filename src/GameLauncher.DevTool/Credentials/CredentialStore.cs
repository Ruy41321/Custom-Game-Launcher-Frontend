using System.Text.Json;
using GameLauncher.Infrastructure.Configuration;

namespace GameLauncher.DevTool.Credentials;

/// <summary>
/// Tokens saved by <c>gldev login</c>, one per server, in the user's own data directory. In clear
/// for the reasons <c>FileTokenStore</c> gives, and readable by the owner alone on Unix.
/// </summary>
public sealed class CredentialStore(string filePath)
{
    public const string HomeVariable = "GLDEV_HOME";

    public string FilePath { get; } = filePath;

    public static CredentialStore ForCurrentUser()
    {
        string? home = Environment.GetEnvironmentVariable(HomeVariable);
        string directory = !string.IsNullOrWhiteSpace(home)
            ? home
            : Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData,
                    Environment.SpecialFolderOption.Create),
                "gldev");

        return new CredentialStore(Path.Combine(directory, "credentials.json"));
    }

    public SavedCredentials Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<SavedCredentials>(
                    File.ReadAllText(FilePath), LauncherJsonSerializer.Options) ?? new()
                : new();
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            throw new ToolException(
                ExitCode.NotAuthenticated,
                $"{FilePath} cannot be read. Delete it and run `gldev login` again.",
                exception);
        }
    }

    public void Save(SavedCredentials credentials)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

        // Written beside and moved into place, with the permissions set before the content.
        string temporary = FilePath + ".tmp";
        using (FileStream stream = File.Create(temporary))
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(
                    stream.SafeFileHandle, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            JsonSerializer.Serialize(stream, credentials, LauncherJsonSerializer.Options);
        }

        File.Move(temporary, FilePath, overwrite: true);
    }
}

public sealed record SavedCredentials
{
    /// <summary>The server the last login was for, used when nothing else names one.</summary>
    public string? Server { get; init; }

    public Dictionary<string, string> Tokens { get; init; } = [];

    /// <summary>A record prints its members, and these must not reach a log.</summary>
    public override string ToString() => $"SavedCredentials {{ Tokens = {Tokens.Count} }}";
}
