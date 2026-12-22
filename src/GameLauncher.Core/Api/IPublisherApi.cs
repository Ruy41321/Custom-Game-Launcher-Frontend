using GameLauncher.Core.Models;

namespace GameLauncher.Core.Api;

/// <summary>
/// The people who publish on this server, and an account's own public page. Only where
/// <see cref="PublisherCapabilities.Supported"/> says so: an older server has none of these routes.
/// </summary>
public interface IPublisherApi
{
    Task<PagedResult<PublisherProfile>> ListAsync(
        string search, int page, CancellationToken cancellationToken = default);

    /// <summary>
    /// An account with nothing public is a <see cref="ApiErrorCode.NotFound"/>, as if it did not
    /// exist.
    /// </summary>
    Task<PublisherProfile> GetAsync(
        string publisherId, CancellationToken cancellationToken = default);

    Task<PagedResult<Game>> GetProductsAsync(
        string publisherId, GameQuery query, CancellationToken cancellationToken = default);

    Task<PublisherProfile> GetOwnAsync(CancellationToken cancellationToken = default);

    Task<PublisherProfile> SetBioAsync(
        string bio, CancellationToken cancellationToken = default);

    Task<PublisherProfile> SetAvatarAsync(
        byte[] content, CancellationToken cancellationToken = default);

    Task RemoveAvatarAsync(CancellationToken cancellationToken = default);
}
