using System.Text.Json;
using GameLauncher.Core.Api;
using GameLauncher.Core.Models;
using GameLauncher.Core.Publishing;
using GameLauncher.DevTool.Credentials;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GameLauncher.DevTool.Tests;

public sealed class CommandLineTests : IDisposable
{
    private readonly ToolFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Theory]
    [InlineData("status", "--token", ToolFixture.Secret)]
    [InlineData("status", "--token=x")]
    [InlineData("game", "list", ToolFixture.Secret)]
    [InlineData("login", ToolFixture.Secret)]
    public async Task ATokenOnTheCommandLineIsRefusedAndNotRepeated(params string[] arguments)
    {
        Assert.Equal((int)ExitCode.Usage, await _fixture.RunAsync(arguments));
        Assert.DoesNotContain(ToolFixture.Secret, _fixture.Console.Said, StringComparison.Ordinal);
        Assert.Contains("login", _fixture.Console.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoginChecksTheTokenSavesItAndNeverPrintsIt()
    {
        _fixture.Console.Typed.Enqueue(ToolFixture.Secret);

        Assert.Equal(0, await _fixture.RunAsync("login", "--server", "https://games.example.test"));

        SavedCredentials saved = _fixture.Store.Load();
        Assert.Equal(ToolFixture.Secret, saved.Tokens["https://games.example.test/api/v1/"]);
        Assert.DoesNotContain(ToolFixture.Secret, _fixture.Console.Answer, StringComparison.Ordinal);
        Assert.DoesNotContain(ToolFixture.Secret, saved.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoginSavesNothingTheServerRefuses()
    {
        _fixture.Console.Typed.Enqueue(ToolFixture.Secret);
        _fixture.Tokens.DescribeAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException(ApiErrorCode.Unauthenticated, "revoked"));

        Assert.Equal((int)ExitCode.NotAuthenticated, await _fixture.RunAsync("login"));
        Assert.Empty(_fixture.Store.Load().Tokens);
    }

    [Fact]
    public async Task PublishUploadsADraftAndSaysPlayersSeeNothing()
    {
        Assert.Equal(0, await _fixture.RunAsync(
            ["publish", "--game", "game", "--version", "2.0.0", .. _fixture.BuildOptions]));

        await _fixture.Publishing.Received(1).CreateVersionAsync(
            "game-id",
            Arg.Is<CreateVersionRequest>(request => request!.Semver == "2.0.0" && !request.Publish),
            Arg.Any<CancellationToken>());
        await _fixture.Publishing.DidNotReceive().UpdateVersionAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<VersionChanges>(), Arg.Any<CancellationToken>());
        Assert.Contains("draft", _fixture.Console.Answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GoingLiveNeedsAYesThatAScriptGivesWithAnOption()
    {
        string[] command =
            ["publish", "--game", "game", "--version", "2.0.0", "--go-live", .. _fixture.BuildOptions];

        Assert.Equal((int)ExitCode.ConfirmationRequired, await _fixture.RunAsync(command));
        Assert.Contains("everyone gets it", _fixture.Console.Said, StringComparison.Ordinal);
        await _fixture.Builds.DidNotReceive().PublishAsync(
            Arg.Any<PublishRequest>(), Arg.Any<IProgress<PublishProgress>?>(), Arg.Any<CancellationToken>());

        Assert.Equal(0, await _fixture.RunAsync([.. command, "--yes"]));
        await _fixture.Publishing.Received(1).UpdateVersionAsync(
            "game-id", "new", new VersionChanges { Published = true }, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ABuildOnADraftIsReplacedAndOneThatIsOutNeedsSayingSo()
    {
        Assert.Equal(0, await _fixture.RunAsync(
            ["publish", "--game", "game", "--version", "1.2.0", .. _fixture.BuildOptions]));
        await _fixture.Builds.Received(1).PublishAsync(
            Arg.Is<PublishRequest>(request => request!.Replace && request.VersionId == "v3"),
            Arg.Any<IProgress<PublishProgress>?>(),
            Arg.Any<CancellationToken>());

        string[] live = ["publish", "--game", "game", "--version", "1.1.0", .. _fixture.BuildOptions];
        Assert.Equal((int)ExitCode.Refused, await _fixture.RunAsync(live));
        Assert.Equal((int)ExitCode.ConfirmationRequired, await _fixture.RunAsync([.. live, "--replace"]));
        Assert.Equal(0, await _fixture.RunAsync([.. live, "--replace", "--yes"]));
    }

    [Fact]
    public async Task ABuildWithAnErrorIsNotUploaded()
    {
        Assert.Equal((int)ExitCode.CheckFailed, await _fixture.RunAsync(
            "publish", "--game", "game", "--version", "2.0.0",
            "--directory", _fixture.BuildDirectory, "--executable", "Missing.exe"));

        Assert.Empty(_fixture.Builds.ReceivedCalls());
        await _fixture.Publishing.DidNotReceive().CreateVersionAsync(
            Arg.Any<string>(), Arg.Any<CreateVersionRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RollbackWithdrawsWhatPlayersHaveAndNotTheNewestDraft()
    {
        Assert.Equal((int)ExitCode.ConfirmationRequired, await _fixture.RunAsync("rollback", "--game", "game"));
        Assert.Contains("1.1.0 is withdrawn", _fixture.Console.Said, StringComparison.Ordinal);
        Assert.Contains("go back to 1.0.0", _fixture.Console.Said, StringComparison.Ordinal);

        Assert.Equal(0, await _fixture.RunAsync("rollback", "--game", "game", "--yes"));
        await _fixture.Publishing.Received(1).UpdateVersionAsync(
            "game-id", "v2", new VersionChanges { Published = false }, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RollbackSaysThatPhonesDoNotGoBack()
    {
        _fixture.Detail = _fixture.Detail with
        {
            Builds =
            [
                ToolFixture.Build("a1", "v1", 1, GamePlatform.Android),
                ToolFixture.Build("a2", "v2", 2, GamePlatform.Android),
            ],
        };

        await _fixture.RunAsync("rollback", "--game", "game");

        Assert.Contains("Android refuses to go back", _fixture.Console.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishingAVersionThatPlayersWouldNotGetSaysSo()
    {
        _fixture.Detail = _fixture.Detail with
        {
            Builds = [ToolFixture.Build("b2", "v2", 5), ToolFixture.Build("b3", "v3", 3)],
        };

        await _fixture.RunAsync("version", "publish", "--game", "game", "--version", "1.2.0");

        Assert.Contains("keep getting 1.1.0", _fixture.Console.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeletionIsAskedAboutAndNoIsTheDefault()
    {
        _fixture.Console.Interactive = true;
        _fixture.Console.Typed.Enqueue("");
        string[] command = ["game", "delete", "--game", "game"];

        Assert.Equal((int)ExitCode.ConfirmationRequired, await _fixture.RunAsync(command));
        await _fixture.Publishing.DidNotReceive().DeleteGameAsync(
            Arg.Any<string>(), Arg.Any<CancellationToken>());

        _fixture.Console.Typed.Enqueue("y");
        Assert.Equal(0, await _fixture.RunAsync(command));
        await _fixture.Publishing.Received(1).DeleteGameAsync("game-id", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AMissingScopeIsNamedInAWayAProgramCanRead()
    {
        _fixture.Publishing.DeleteGameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException(ApiErrorCode.Forbidden, "no")
            {
                Rule = ToolErrors.ScopeMissingRule,
                RuleArgs = ["delete"],
            });

        Assert.Equal(
            (int)ExitCode.NotAllowed,
            await _fixture.RunAsync("game", "delete", "--game", "game", "--yes", "--json"));

        using JsonDocument answer = JsonDocument.Parse(_fixture.Console.Answer);
        Assert.False(answer.RootElement.GetProperty("ok").GetBoolean());
        JsonElement error = answer.RootElement.GetProperty("error");
        Assert.Equal("notAllowed", error.GetProperty("code").GetString());
        Assert.Contains("scope delete", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("game", "list", "--unknown", "x")]
    [InlineData("game", "show", "--game")]
    [InlineData("game", "visibility", "--game", "game", "--to", "everyone", "--yes")]
    [InlineData("game", "edit", "--game", "game")]
    [InlineData("status", "--server", "http://games.example.test")]
    public async Task ACommandThatMakesNoSenseIsAUsageError(params string[] arguments) =>
        Assert.Equal((int)ExitCode.Usage, await _fixture.RunAsync(arguments));

    [Fact]
    public async Task TheProjectFileAnswersForWhatIsLeftOut()
    {
        string file = Path.Combine(_fixture.Root, "gldev.json");
        Assert.Equal(0, await _fixture.RunAsync(
            "init", "--config", file, "--game", "game", "--directory", "build", "--executable", "Game.exe"));

        Assert.Equal(0, await _fixture.RunAsync("check", "--config", _fixture.Root));
        Assert.Contains("No problems found", _fixture.Console.Answer, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "game": "game", "token": "x" }""")]
    [InlineData("""{ "game": "game", "server": "https://elsewhere.test" }""")]
    public async Task AProjectFileCannotNameATokenOrAServer(string content)
    {
        string file = Path.Combine(_fixture.Root, "gldev.json");
        await File.WriteAllTextAsync(file, content, TestContext.Current.CancellationToken);

        Assert.Equal((int)ExitCode.Usage, await _fixture.RunAsync("check", "--config", file));
    }
}
