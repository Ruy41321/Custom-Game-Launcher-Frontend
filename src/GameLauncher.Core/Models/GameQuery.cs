using GameLauncher.Core.Updates;

namespace GameLauncher.Core.Models;

/// <summary>
/// Sort orders Explore accepts. An unknown value falls back to the default server-side rather
/// than failing, so this enum can grow without breaking against an older server.
/// </summary>
public enum GameSort
{
    ReleaseDate,
    Title,
    Recent,
    Popular,
}

/// <summary>
/// Which products a listing is asked for. <see cref="Unspecified"/> sends nothing and takes the
/// route's own default: games only in Explore, everything everywhere else.
/// </summary>
public enum CategoryFilter
{
    Unspecified,
    Game,
    Other,
    All,
}

/// <summary>What Explore is being asked for. Every field maps to one query parameter.</summary>
public sealed record GameQuery
{
    /// <summary>Server-side page size ceiling; asking for more is clamped, not rejected.</summary>
    public const int MaxPageSize = 100;

    public const int DefaultPageSize = 20;

    /// <summary>Case-insensitive substring of the title. Null or blank lists everything.</summary>
    public string? Search { get; init; }

    public GameSort Sort { get; init; } = GameSort.ReleaseDate;

    public CategoryFilter Category { get; init; }

    /// <summary>Only what carries every one of these.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>
    /// Only what the operator featured. A server without it ignores the parameter and answers with
    /// the whole catalog, so <see cref="CatalogCapabilities.Featured"/> is asked first.
    /// </summary>
    public bool OnlyFeatured { get; init; }

    /// <summary>Only games with a build for it. Null asks for everything.</summary>
    public GamePlatform? Platform { get; init; }

    /// <summary>1-based, because that is what the UI shows.</summary>
    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = DefaultPageSize;

    /// <summary>
    /// The query string this asks for, without the leading <c>?</c>. Defaults are omitted so a
    /// plain listing is a bare URL, which keeps logs and cache keys readable.
    /// </summary>
    public string ToQueryString()
    {
        List<string> parameters = [];

        if (!string.IsNullOrWhiteSpace(Search))
        {
            parameters.Add("search=" + Uri.EscapeDataString(Search.Trim()));
        }

        if (Sort != GameSort.ReleaseDate)
        {
            parameters.Add("sort=" + Sort switch
            {
                GameSort.Title => "title",
                GameSort.Popular => "popular",
                _ => "recent",
            });
        }

        if (Category != CategoryFilter.Unspecified)
        {
            parameters.Add("category=" + Category switch
            {
                CategoryFilter.Game => "game",
                CategoryFilter.Other => "other",
                _ => "all",
            });
        }

        if (Platform is { } platform)
        {
            parameters.Add("platform=" + ReleaseTargets.NameOf(platform));
        }

        if (Tags.Count > 0)
        {
            parameters.Add("tags=" + string.Join(',', Tags.Select(Uri.EscapeDataString)));
        }

        if (OnlyFeatured)
        {
            parameters.Add("featured=true");
        }

        if (Page > 1)
        {
            parameters.Add("page=" + Math.Max(1, Page).ToString(
                System.Globalization.CultureInfo.InvariantCulture));
        }

        if (PageSize != DefaultPageSize)
        {
            parameters.Add("pageSize=" + Math.Clamp(PageSize, 1, MaxPageSize).ToString(
                System.Globalization.CultureInfo.InvariantCulture));
        }

        return string.Join('&', parameters);
    }
}
