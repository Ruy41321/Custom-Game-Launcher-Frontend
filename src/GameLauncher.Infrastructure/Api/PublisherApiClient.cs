using System.Globalization;
using GameLauncher.Core.Api;
using GameLauncher.Core.Models;

namespace GameLauncher.Infrastructure.Api;

/// <summary>Publisher pages, on the authenticated <see cref="HttpClient"/>.</summary>
public sealed class PublisherApiClient(HttpClient httpClient) : IPublisherApi
{
    private readonly ApiTransport _transport = new(httpClient);

    public Task<PagedResult<PublisherProfile>> ListAsync(
        string search, int page, CancellationToken cancellationToken = default)
    {
        string path = "publishers?page="
            + Math.Max(page, 1).ToString(CultureInfo.InvariantCulture);

        if (!string.IsNullOrWhiteSpace(search))
        {
            path += "&search=" + Uri.EscapeDataString(search.Trim());
        }

        return _transport.GetAsync<PagedResult<PublisherProfile>>(path, cancellationToken);
    }

    public Task<PublisherProfile> GetAsync(
        string publisherId, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<PublisherProfile>(PathOf(publisherId), cancellationToken);

    public Task<PagedResult<Game>> GetProductsAsync(
        string publisherId, GameQuery query, CancellationToken cancellationToken = default)
    {
        string parameters = query.ToQueryString();
        return _transport.GetAsync<PagedResult<Game>>(
            PathOf(publisherId) + "/products" + (parameters.Length == 0 ? "" : "?" + parameters),
            cancellationToken);
    }

    public Task<PublisherProfile> GetOwnAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<PublisherProfile>("me/profile", cancellationToken);

    public Task<PublisherProfile> SetBioAsync(
        string bio, CancellationToken cancellationToken = default) =>
        _transport.PatchAsync<PublisherProfile>(
            "me/profile", new BioChange(bio), cancellationToken);

    public Task<PublisherProfile> SetAvatarAsync(
        byte[] content, CancellationToken cancellationToken = default) =>
        // Not an image type, for the reason PublishingApiClient.UploadMediaAsync gives.
        _transport.PostBytesAsync<PublisherProfile>(
            "me/avatar", content, "application/octet-stream", cancellationToken);

    public Task RemoveAvatarAsync(CancellationToken cancellationToken = default) =>
        _transport.DeleteAsync("me/avatar", cancellationToken);

    private static string PathOf(string publisherId) =>
        "publishers/" + Uri.EscapeDataString(publisherId);

    private sealed record BioChange(string Bio);
}
