using GameLauncher.Core.Api;
using GameLauncher.Core.Models;

namespace GameLauncher.Infrastructure.Api;

public sealed class DeveloperTokenApiClient(HttpClient httpClient) : IDeveloperTokenApi
{
    private const string TokensPath = "me/developer-tokens";

    private readonly ApiTransport _transport = new(httpClient);

    public async Task<IReadOnlyList<DeveloperToken>> ListAsync(
        CancellationToken cancellationToken = default) =>
        (await _transport.GetAsync<TokenList>(TokensPath, cancellationToken)
            .ConfigureAwait(false)).Items;

    public Task<CreatedDeveloperToken> CreateAsync(
        CreateDeveloperTokenRequest request, CancellationToken cancellationToken = default) =>
        _transport.PostAsync<CreatedDeveloperToken>(TokensPath, request, cancellationToken);

    public Task RevokeAsync(string tokenId, CancellationToken cancellationToken = default) =>
        _transport.DeleteAsync(
            TokensPath + "/" + Uri.EscapeDataString(tokenId), cancellationToken);

    public Task<TokenDescription> DescribeAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<TokenDescription>("me/token", cancellationToken);

    private sealed record TokenList
    {
        public IReadOnlyList<DeveloperToken> Items { get; init; } = [];
    }
}
