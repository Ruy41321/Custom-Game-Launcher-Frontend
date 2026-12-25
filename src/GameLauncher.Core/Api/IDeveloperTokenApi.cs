using GameLauncher.Core.Models;

namespace GameLauncher.Core.Api;

public sealed record CreateDeveloperTokenRequest
{
    public required string Name { get; init; }

    public required IReadOnlyList<string> Scopes { get; init; }

    public bool AllGames { get; init; }

    public IReadOnlyList<string> GameIds { get; init; } = [];

    public int ExpiresInDays { get; init; }
}

/// <summary>
/// The credentials an account gives to its programs. All of it needs a signed-in session, except
/// <see cref="DescribeAsync"/>, which is what a program holding a token asks about itself.
/// </summary>
public interface IDeveloperTokenApi
{
    Task<IReadOnlyList<DeveloperToken>> ListAsync(CancellationToken cancellationToken = default);

    Task<CreatedDeveloperToken> CreateAsync(
        CreateDeveloperTokenRequest request, CancellationToken cancellationToken = default);

    Task RevokeAsync(string tokenId, CancellationToken cancellationToken = default);

    Task<TokenDescription> DescribeAsync(CancellationToken cancellationToken = default);
}
