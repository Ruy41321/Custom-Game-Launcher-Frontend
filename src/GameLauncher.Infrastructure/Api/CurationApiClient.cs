using GameLauncher.Core.Api;

namespace GameLauncher.Infrastructure.Api;

/// <summary>The operator's choices, on the authenticated <see cref="HttpClient"/>.</summary>
public sealed class CurationApiClient(HttpClient httpClient) : ICurationApi
{
    private readonly ApiTransport _transport = new(httpClient);

    public Task SetFeaturedAsync(
        string idOrSlug, bool featured, CancellationToken cancellationToken = default)
    {
        string path = "games/" + Uri.EscapeDataString(idOrSlug) + "/featured";
        return featured
            ? _transport.PutAsync(path, cancellationToken)
            : _transport.DeleteAsync(path, cancellationToken);
    }
}
