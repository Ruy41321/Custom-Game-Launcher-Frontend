using System.Text.Json;
using GameLauncher.Core.Authentication;
using GameLauncher.Core.Configuration;
using GameLauncher.Infrastructure.Configuration;

namespace GameLauncher.DevTool.Credentials;

/// <summary>
/// Which server, and with which token.
///
/// A project file cannot say either. It travels with a repository, and one that could name a
/// server would be a way to have somebody's token sent to it.
/// </summary>
public sealed record ToolConnection(string Server, string? Token) : IAccessTokenSource
{
    public const string TokenVariable = "GLDEV_TOKEN";
    public const string ServerVariable = "GLDEV_SERVER";
    public const string TokenPrefix = "gldev_";

    public static ToolConnection Resolve(string? serverOption, CredentialStore store)
    {
        SavedCredentials saved = store.Load();
        string server = Normalize(
            FirstOf(
                serverOption,
                Environment.GetEnvironmentVariable(ServerVariable),
                saved.Server,
                ShippedServer())
            ?? throw new ToolException(
                ExitCode.Usage, $"No server. Use --server or set {ServerVariable}."));

        string? token = FirstOf(
            Environment.GetEnvironmentVariable(TokenVariable),
            saved.Tokens.GetValueOrDefault(server));

        return new ToolConnection(server, token?.Trim());
    }

    /// <summary>
    /// The address as it is stored and called. HTTPS except on this machine: the token goes with
    /// every request.
    /// </summary>
    public static string Normalize(string server)
    {
        if (!Uri.TryCreate(server.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new ToolException(ExitCode.Usage, $"{server} is not a server address.");
        }

        if (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
        {
            throw new ToolException(
                ExitCode.Usage,
                $"{server} is not HTTPS, and a token sent to it could be read on the way.");
        }

        string path = uri.AbsolutePath.TrimEnd('/');
        return uri.GetLeftPart(UriPartial.Authority) + (path.Length == 0 ? "/api/v1" : path) + "/";
    }

    public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Token ?? throw new ToolException(
            ExitCode.NotAuthenticated,
            $"No token for {Server}. Create one in the launcher's developer section, then run "
            + $"`gldev login` or set {TokenVariable}."));

    /// <summary>A record prints its members, and one of these is the token.</summary>
    public override string ToString() => $"ToolConnection {{ Server = {Server} }}";

    private static string? ShippedServer()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "launcher.config.json");
        return File.Exists(path)
            ? JsonSerializer.Deserialize<LauncherConfiguration>(
                File.ReadAllText(path), LauncherJsonSerializer.Options)?.ApiBaseUrl
            : null;
    }

    private static string? FirstOf(params string?[] candidates) =>
        candidates.FirstOrDefault(candidate => !string.IsNullOrWhiteSpace(candidate));
}
