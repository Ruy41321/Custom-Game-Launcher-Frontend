using System.Net;
using GameLauncher.Core.Models;
using GameLauncher.Infrastructure.Api;

namespace GameLauncher.Infrastructure.Tests.Api;

public sealed class PublisherApiClientTests
{
    // What PublisherController serialises.
    private const string Profile = """
        {
          "id": "p1", "displayName": "Studio", "bio": "One\nTwo",
          "avatarUrl": "https://files.example/a.png", "gameCount": 3, "otherCount": 1
        }
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static PublisherApiClient Over(StubHttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://launcher.example/api/v1/") });

    [Fact]
    public async Task TheListIsReadWithItsCounts()
    {
        var handler = StubHttpMessageHandler.RespondingWith(
            HttpStatusCode.OK, $$"""{"items":[{{Profile}}],"total":1,"limit":20,"offset":0}""");

        PagedResult<PublisherProfile> page = await Over(handler).ListAsync(" a b ", 2, Token);

        Assert.Equal("/api/v1/publishers?page=2&search=a%20b", handler.LastRequest.PathAndQuery);
        PublisherProfile publisher = Assert.Single(page.Items);
        Assert.Equal("One\nTwo", publisher.Bio);
        Assert.Equal(3, publisher.GameCount);
        Assert.Equal(1, publisher.OtherCount);
    }

    [Fact]
    public async Task ProductsCarryTheCategoryAskedFor()
    {
        var handler = StubHttpMessageHandler.RespondingWith(
            HttpStatusCode.OK,
            """{"items":[{"id":"g1","category":"other"}],"total":1,"limit":20,"offset":0}""");

        PagedResult<Game> page = await Over(handler).GetProductsAsync(
            "p/1", new GameQuery { Category = CategoryFilter.Other }, Token);

        Assert.Equal(
            "/api/v1/publishers/p%2F1/products?category=other", handler.LastRequest.PathAndQuery);
        Assert.Equal(GameCategory.Other, Assert.Single(page.Items).Category);
    }

    [Fact]
    public async Task TheOwnProfileIsWrittenUnderMe()
    {
        var handler = StubHttpMessageHandler.RespondingWith(HttpStatusCode.OK, Profile);

        PublisherProfile saved = await Over(handler).SetBioAsync("One\nTwo", Token);

        Assert.Equal("/api/v1/me/profile", handler.LastRequest.PathAndQuery);
        Assert.Equal("Studio", saved.DisplayName);
    }
}
