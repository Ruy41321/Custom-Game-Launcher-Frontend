using System.IO.Pipelines;
using System.Text.Json;
using GameLauncher.Core.Api;
using GameLauncher.Core.Models;
using GameLauncher.Core.Publishing;
using GameLauncher.DevTool.Operations;
using GameLauncher.DevTool.Protocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NSubstitute;

namespace GameLauncher.DevTool.Tests;

/// <summary>Spoken to by a real client, over streams instead of a process.</summary>
public sealed class ToolServerTests : IAsyncDisposable
{
    private readonly ToolFixture _fixture = new();
    private readonly CancellationTokenSource _stopping = new();
    private McpClient? _client;
    private Task _running = Task.CompletedTask;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private async Task<McpClient> ConnectAsync(TimeSpan? patience = null)
    {
        Pipe toServer = new();
        Pipe toClient = new();
        ToolServer server = new(_fixture.Host(), null, _stopping.Token, patience: patience);
        _running = server.RunAsync(
            new StreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream()), _stopping.Token);
        _client = await McpClient.CreateAsync(
            new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()),
            cancellationToken: Cancellation);
        return _client;
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync();
        }

        await _stopping.CancelAsync();
        try
        {
            await _running;
        }
        catch (OperationCanceledException)
        {
            // It was asked to stop.
        }

        _stopping.Dispose();
        _fixture.Dispose();
    }

    private static async Task<CallToolResult> CallAsync(
        McpClient client, string tool, params (string Name, object? Value)[] arguments) =>
        await client.CallToolAsync(
            tool, arguments.ToDictionary(pair => pair.Name, pair => pair.Value), cancellationToken: Cancellation);

    private static string TextOf(CallToolResult result) =>
        string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));

    private static string ConfirmationIn(CallToolResult result) =>
        result.StructuredContent!.Value.GetProperty("data").GetProperty("confirmation").GetString()!;

    [Fact]
    public async Task ListsOnlyWhatTheTokenAllows()
    {
        _fixture.Scopes = [TokenScopes.Read, TokenScopes.UploadBuilds];
        McpClient client = await ConnectAsync();

        string[] names = [.. (await client.ListToolsAsync(cancellationToken: Cancellation)).Select(tool => tool.Name)];

        Assert.Contains("publish", names);
        Assert.Contains("build_delete", names);
        Assert.Contains("job_status", names);
        Assert.DoesNotContain("version_publish", names);
        Assert.DoesNotContain("rollback", names);
        Assert.DoesNotContain("game_delete", names);
        Assert.DoesNotContain("media_add", names);
    }

    [Fact]
    public async Task EveryScopeTogetherListsEverythingTheCommandLineHas()
    {
        McpClient client = await ConnectAsync();

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: Cancellation);

        Assert.Equal(OperationCatalogue.All.Count + 1, tools.Count);
        Tool publish = tools.Single(tool => tool.Name == "publish").ProtocolTool;
        Assert.False(publish.InputSchema.GetProperty("properties").TryGetProperty("go_live", out _));
        // Nothing here may ask for a secret, or for somewhere to send it.
        Assert.All(tools, tool =>
        {
            JsonElement properties = tool.ProtocolTool.InputSchema.GetProperty("properties");
            Assert.False(properties.TryGetProperty("token", out _));
            Assert.False(properties.TryGetProperty("server", out _));
        });
    }

    [Fact]
    public async Task PublishingTakesTwoCallsAndTheValueWorksOnce()
    {
        McpClient client = await ConnectAsync();
        (string, object?)[] arguments = [("game", "game"), ("version", "1.2.0")];

        CallToolResult first = await CallAsync(client, "version_publish", arguments);
        Assert.StartsWith("NOTHING WAS DONE", TextOf(first), StringComparison.Ordinal);
        Assert.Contains("The Game 1.2.0 is published", TextOf(first), StringComparison.Ordinal);
        await AssertPublishedAsync(times: 0);

        (string, object?) confirmation = ("confirmation", ConfirmationIn(first));
        CallToolResult second = await CallAsync(client, "version_publish", [.. arguments, confirmation]);
        Assert.NotEqual(true, second.IsError);
        await AssertPublishedAsync(times: 1);

        CallToolResult again = await CallAsync(client, "version_publish", [.. arguments, confirmation]);
        Assert.StartsWith("NOTHING WAS DONE", TextOf(again), StringComparison.Ordinal);
        await AssertPublishedAsync(times: 1);
    }

    [Fact]
    public async Task AConfirmationIsForOneActionOnOneThing()
    {
        McpClient client = await ConnectAsync();
        string confirmation = ConfirmationIn(await CallAsync(
            client, "version_withdraw", ("game", "game"), ("version", "1.0.0")));

        await CallAsync(
            client, "version_withdraw", ("game", "game"), ("version", "1.1.0"), ("confirmation", confirmation));
        await CallAsync(client, "game_delete", ("game", "game"), ("confirmation", "yes"));

        await _fixture.Publishing.DidNotReceive().UpdateVersionAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<VersionChanges>(), Arg.Any<CancellationToken>());
        await _fixture.Publishing.DidNotReceive().DeleteGameAsync(
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AConfirmationIsForWhatWasShown()
    {
        McpClient client = await ConnectAsync();
        string confirmation = ConfirmationIn(await CallAsync(client, "game_delete", ("game", "game")));

        // Something was uploaded in the meantime, and the developer has not seen it.
        _fixture.Detail = _fixture.Detail with
        {
            Builds = [.. _fixture.Detail.Builds, ToolFixture.Build("b4", "v3", 4, GamePlatform.Linux)],
        };
        await CallAsync(client, "game_delete", ("game", "game"), ("confirmation", confirmation));

        await _fixture.Publishing.DidNotReceive().DeleteGameAsync(
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AnUploadCannotGoLiveFromHere()
    {
        McpClient client = await ConnectAsync();

        CallToolResult refused = await CallAsync(
            client, "publish", ("game", "game"), ("version", "2.0.0"),
            ("directory", _fixture.BuildDirectory), ("executable", "Game.exe"), ("go_live", true));
        Assert.True(refused.IsError);

        CallToolResult uploaded = await CallAsync(
            client, "publish", ("game", "game"), ("version", "2.0.0"),
            ("directory", _fixture.BuildDirectory), ("executable", "Game.exe"));
        Assert.NotEqual(true, uploaded.IsError);
        Assert.Contains("draft", TextOf(uploaded), StringComparison.Ordinal);
        await AssertPublishedAsync(times: 0);
    }

    [Fact]
    public async Task ALongUploadIsFollowedAsAJob()
    {
        TaskCompletionSource<PublishResult> upload = new();
        _fixture.Builds.PublishAsync(
            Arg.Any<PublishRequest>(), Arg.Any<IProgress<PublishProgress>?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.Arg<IProgress<PublishProgress>?>()?.Report(new PublishProgress
                {
                    Phase = PublishPhase.Uploading,
                    UploadedBytes = 1,
                    TotalBytes = 2,
                });
                return upload.Task;
            });
        McpClient client = await ConnectAsync(patience: TimeSpan.FromMilliseconds(200));
        (string, object?)[] arguments =
        [
            ("game", "game"), ("version", "2.0.0"),
            ("directory", _fixture.BuildDirectory), ("executable", "Game.exe"),
        ];

        CallToolResult started = await CallAsync(client, "publish", arguments);
        Assert.Contains("job-1", TextOf(started), StringComparison.Ordinal);
        Assert.True((await CallAsync(client, "publish", arguments)).IsError);
        Assert.Contains("50%", TextOf(await CallAsync(client, "job_status", ("job", "job-1"))), StringComparison.Ordinal);

        upload.SetResult(new PublishResult { Build = ToolFixture.Build("done", "new", 9) });
        Assert.Contains(
            "Uploaded", TextOf(await CallAsync(client, "job_status", ("job", "job-1"))), StringComparison.Ordinal);
    }

    private Task<GameVersion> AssertPublishedAsync(int times) =>
        _fixture.Publishing.Received(times).UpdateVersionAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            new VersionChanges { Published = true },
            Arg.Any<CancellationToken>());
}
