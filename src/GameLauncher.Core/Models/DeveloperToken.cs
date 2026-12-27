using System.Text.Json.Serialization;
using GameLauncher.Core.Json;

namespace GameLauncher.Core.Models;

/// <summary>
/// What a developer token may do, by the names the server uses. Strings rather than an enum: the
/// server says which ones it knows, and one this client has never heard of still has to be listed
/// on a token that has it.
/// </summary>
public static class TokenScopes
{
    public const string Read = "read";
    public const string Profile = "profile";
    public const string CreateGames = "games.create";
    public const string EditGames = "games.edit";
    public const string Visibility = "games.visibility";
    public const string Media = "media";
    public const string Devlog = "devlog";
    public const string UploadBuilds = "builds.upload";
    public const string PublishVersions = "versions.publish";
    public const string Delete = "delete";

    /// <summary>In the order a page lists them: from looking to destroying.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Read, UploadBuilds, PublishVersions, CreateGames, EditGames,
        Visibility, Media, Devlog, Profile, Delete,
    ];
}

public enum TokenPreset
{
    /// <summary>Uploads that players never see until somebody publishes them.</summary>
    Drafts,

    /// <summary>The same, and may publish them.</summary>
    PublishBuilds,

    /// <summary>The page: texts, pictures and devlog. No builds.</summary>
    PageContents,

    Everything,

    /// <summary>Scopes picked one by one.</summary>
    Custom,
}

public static class TokenPresets
{
    /// <summary>
    /// Every preset includes <see cref="TokenScopes.Read"/>: without it a tool cannot find the
    /// game it is asked to work on.
    /// </summary>
    public static IReadOnlyList<string> ScopesOf(TokenPreset preset) => preset switch
    {
        TokenPreset.Drafts => [TokenScopes.Read, TokenScopes.UploadBuilds],
        TokenPreset.PublishBuilds =>
            [TokenScopes.Read, TokenScopes.UploadBuilds, TokenScopes.PublishVersions],
        TokenPreset.PageContents =>
            [TokenScopes.Read, TokenScopes.EditGames, TokenScopes.Media, TokenScopes.Devlog],
        TokenPreset.Everything => TokenScopes.All,
        _ => [],
    };
}

public enum DeveloperTokenStatus
{
    Active,
    Expired,
    Revoked,
}

public sealed record TokenGame
{
    public string Id { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;
}

/// <summary>A credential for a program, as its owner sees it afterwards: without the secret.</summary>
public record DeveloperToken
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    /// <summary>The first characters of the secret, enough to tell two tokens apart.</summary>
    public string Hint { get; init; } = string.Empty;

    public IReadOnlyList<string> Scopes { get; init; } = [];

    public bool AllGames { get; init; }

    public IReadOnlyList<TokenGame> Games { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    [JsonConverter(typeof(OptionalDateTimeOffsetConverter))]
    public DateTimeOffset? LastUsedAt { get; init; }

    public DeveloperTokenStatus Status { get; init; }

    public bool Allows(string scope) => Scopes.Contains(scope, StringComparer.Ordinal);
}

/// <summary>The one answer that carries the secret. Nothing can ask for it again.</summary>
public sealed record CreatedDeveloperToken : DeveloperToken
{
    public string Secret { get; init; } = string.Empty;

    /// <summary>A record prints its members, and this one must not reach a log.</summary>
    public override string ToString() => $"CreatedDeveloperToken {{ Id = {Id} }}";
}

public sealed record TokenAccount
{
    public string DisplayName { get; init; } = string.Empty;

    public long UploadQuotaBytes { get; init; }

    public long UploadUsedBytes { get; init; }
}

/// <summary>What the token making the request is and may do.</summary>
public sealed record TokenDescription : DeveloperToken
{
    public TokenAccount Account { get; init; } = new();
}
