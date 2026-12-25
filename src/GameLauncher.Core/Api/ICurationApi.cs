namespace GameLauncher.Core.Api;

/// <summary>
/// What the operator of a server decides about other people's games. Apart from
/// <see cref="IPublishingApi"/> because it needs <c>admin.games.manage</c>, which no publisher has.
/// </summary>
public interface ICurationApi
{
    /// <summary>Puts a public game at the top of Explore for everybody, or takes it down.</summary>
    Task SetFeaturedAsync(
        string idOrSlug, bool featured, CancellationToken cancellationToken = default);
}
