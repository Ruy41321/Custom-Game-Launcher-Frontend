using System.Text.Json.Serialization;
using GameLauncher.Core.Json;
using GameLauncher.Core.Updates;

namespace GameLauncher.Core.Models;

/// <summary>Who published a game. The server never exposes a publisher's address.</summary>
public sealed record Publisher
{
    public string Id { get; init; } = string.Empty;

    public string DisplayName { get; init; } = string.Empty;
}

/// <summary>
/// Mirrors the server's <c>game_visibility</c> enum. The client uses it only to label a
/// publisher's own drafts: what Explore lists is decided server-side (see D8).
/// </summary>
public enum GameVisibility
{
    Draft,
    Unlisted,
    Public,
}

/// <summary>
/// Mirrors the server's <c>game_category</c>: a tool, a wallpaper pack, a level editor is
/// <see cref="Other"/>, and is a game in every other respect.
/// </summary>
public enum GameCategory
{
    Game,
    Other,
}

/// <summary>A catalog entry as returned by Explore, game detail and the library.</summary>
public sealed record Game
{
    public string Id { get; init; } = string.Empty;

    /// <summary>Human-readable identifier; accepted anywhere an id is, on every route.</summary>
    public string Slug { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string Summary { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    /// <summary>Null when the publisher has not announced one.</summary>
    [JsonConverter(typeof(OptionalDateOnlyConverter))]
    public DateOnly? ReleaseDate { get; init; }

    public GameVisibility Visibility { get; init; }

    /// <summary>A server older than this field has only games.</summary>
    public GameCategory Category { get; init; } = GameCategory.Game;

    /// <summary>What kind of game it is, in the server's own words. Text for the reason Platforms is.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>The operator of the server put it in front of everybody else's.</summary>
    public bool Featured { get; init; }

    /// <summary>
    /// The game's cover, or an empty string when the publisher has not uploaded one. It rides
    /// on the game itself so a grid of cards costs one request rather than one per result;
    /// the rest of the artwork is on the detail page. Empty rather than absent, so a client
    /// reads the field either way instead of checking that the key exists.
    /// </summary>
    public string CoverUrl { get; init; } = string.Empty;

    public bool HasCover => CoverUrl.Length > 0;

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public Publisher Publisher { get; init; } = new();

    /// <summary>
    /// Where the game can be played, as text so that a platform this client has never heard of
    /// is one it ignores. Empty when the server does not say.
    /// </summary>
    public IReadOnlyList<string> Platforms { get; init; } = [];

    /// <summary>True unless the server says it runs elsewhere and not here.</summary>
    public bool RunsOn(GamePlatform platform) =>
        Platforms.Count == 0 || Platforms.Contains(ReleaseTargets.NameOf(platform));
}
