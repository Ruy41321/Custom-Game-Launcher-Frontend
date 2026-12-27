using GameLauncher.DevTool.Credentials;

namespace GameLauncher.DevTool.Tests;

public sealed class ConnectionTests
{
    [Theory]
    [InlineData("https://games.example.test", "https://games.example.test/api/v1/")]
    [InlineData("https://games.example.test/api/v1", "https://games.example.test/api/v1/")]
    [InlineData("http://localhost:8080/api/v1/", "http://localhost:8080/api/v1/")]
    public void AServerIsOneAddressHoweverItIsWritten(string given, string expected) =>
        Assert.Equal(expected, ToolConnection.Normalize(given));

    /// <summary>The token goes with every request.</summary>
    [Theory]
    [InlineData("http://games.example.test")]
    [InlineData("ftp://games.example.test")]
    [InlineData("games.example.test")]
    public void AServerThatWouldExposeTheTokenIsRefused(string given) =>
        Assert.Equal(ExitCode.Usage, Assert.Throws<ToolException>(() => ToolConnection.Normalize(given)).Code);

    [Fact]
    public void PrintingAConnectionDoesNotPrintItsToken() =>
        Assert.DoesNotContain(
            ToolFixture.Secret,
            new ToolConnection("https://games.example.test/", ToolFixture.Secret).ToString(),
            StringComparison.Ordinal);

    [Fact]
    public async Task WithoutATokenItSaysHowToGetOne() =>
        Assert.Equal(ExitCode.NotAuthenticated, (await Assert.ThrowsAsync<ToolException>(
            () => new ToolConnection("https://games.example.test/", null)
                .GetAccessTokenAsync(TestContext.Current.CancellationToken))).Code);
}
