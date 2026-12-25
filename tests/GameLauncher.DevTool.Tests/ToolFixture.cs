using GameLauncher.Core.Android;
using GameLauncher.Core.Api;
using GameLauncher.Core.Models;
using GameLauncher.Core.Publishing;
using GameLauncher.DevTool.Checks;
using GameLauncher.DevTool.Cli;
using GameLauncher.DevTool.Credentials;
using GameLauncher.DevTool.Operations;
using NSubstitute;

namespace GameLauncher.DevTool.Tests;

/// <summary>A server with one game, seen through substitutes, and a build folder on disk.</summary>
public sealed class ToolFixture : IDisposable
{
    public const string Secret = "gldev_abcdefghijklmnop";

    public ToolFixture()
    {
        Directory.CreateDirectory(BuildDirectory);
        File.WriteAllText(Path.Combine(BuildDirectory, "Game.exe"), "game");

        Tokens.DescribeAsync(Arg.Any<CancellationToken>()).Returns(_ => new TokenDescription
        {
            Name = "script",
            Scopes = Scopes,
            AllGames = true,
            ExpiresAt = DateTimeOffset.UnixEpoch.AddYears(60),
            Account = new TokenAccount { DisplayName = "Dev" },
        });
        Capabilities.GetAsync(Arg.Any<CancellationToken>()).Returns(new ServerCapabilities
        {
            Builds = new BuildCapabilities { Replace = true },
        });
        Catalog.GetGameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => Detail);
        Catalog.GetPatchNotesAsync(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PatchNote>());
        Publishing.CreateVersionAsync(
            Arg.Any<string>(), Arg.Any<CreateVersionRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new GameVersion { Id = "new", Semver = call.Arg<CreateVersionRequest>()!.Semver });
        Publishing.UpdateVersionAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<VersionChanges>(), Arg.Any<CancellationToken>())
            .Returns(call => Detail.Versions.FirstOrDefault(version => version.Id == call.ArgAt<string>(1))
                ?? new GameVersion
                {
                    Id = call.ArgAt<string>(1),
                    Semver = "9.9.9",
                    Published = call.Arg<VersionChanges>()!.Published ?? false,
                });
        Builds.PublishAsync(
            Arg.Any<PublishRequest>(), Arg.Any<IProgress<PublishProgress>?>(), Arg.Any<CancellationToken>())
            .Returns(new PublishResult { Build = Build("uploaded", "new", day: 9) });
    }

    public string Root { get; } = Directory.CreateTempSubdirectory("gldev-tests-").FullName;

    public string BuildDirectory => Path.Combine(Root, "build");

    public ICatalogApi Catalog { get; } = Substitute.For<ICatalogApi>();

    public IPublishingApi Publishing { get; } = Substitute.For<IPublishingApi>();

    public IPublisherApi Publisher { get; } = Substitute.For<IPublisherApi>();

    public IDeveloperTokenApi Tokens { get; } = Substitute.For<IDeveloperTokenApi>();

    public IServerCapabilityProvider Capabilities { get; } = Substitute.For<IServerCapabilityProvider>();

    public IBuildPublisher Builds { get; } = Substitute.For<IBuildPublisher>();

    public IApkInspector Apks { get; } = Substitute.For<IApkInspector>();

    public IReadOnlyList<string> Scopes { get; set; } = TokenScopes.All;

    /// <summary>1.0 and 1.1 are out, 1.2 is a draft with a build.</summary>
    public GameDetail Detail { get; set; } = new()
    {
        Game = new Game { Id = "game-id", Slug = "game", Title = "The Game", Visibility = GameVisibility.Public },
        Versions =
        [
            new GameVersion { Id = "v1", Semver = "1.0.0", Published = true },
            new GameVersion { Id = "v2", Semver = "1.1.0", Published = true },
            new GameVersion { Id = "v3", Semver = "1.2.0" },
        ],
        Builds = [Build("b1", "v1", day: 1), Build("b2", "v2", day: 2), Build("b3", "v3", day: 3)],
    };

    public static GameBuild Build(
        string id, string versionId, int day, GamePlatform platform = GamePlatform.Windows) => new()
        {
            Id = id,
            VersionId = versionId,
            Platform = platform,
            Status = BuildStatus.Ready,
            ReadyAt = DateTimeOffset.UnixEpoch.AddDays(day),
        };

    public CredentialStore Store => new(Path.Combine(Root, "store", "credentials.json"));

    public ToolHost Host() => new(new ToolServices(
        Catalog, Publishing, Publisher, Tokens, Capabilities, Builds, new BuildCheck(Apks)));

    public FakeConsole Console { get; } = new();

    public Task<int> RunAsync(params string[] arguments) =>
        new CommandLine(Console, Store, _ => Host()).RunAsync(arguments, TestContext.Current.CancellationToken);

    public string[] BuildOptions => ["--directory", BuildDirectory, "--executable", "Game.exe"];

    public void Dispose()
    {
        Console.Dispose();
        Directory.Delete(Root, recursive: true);
    }
}

public sealed class FakeConsole : IToolConsole, IDisposable
{
    private readonly StringWriter _output = new();
    private readonly StringWriter _messages = new();

    public Queue<string> Typed { get; } = [];

    public TextWriter Output => _output;

    public TextWriter Messages => _messages;

    public string Answer => _output.ToString();

    public string Said => _messages.ToString();

    public bool Interactive { get; set; }

    public bool ShowsProgress => false;

    public string? ReadLine() => Typed.TryDequeue(out string? line) ? line : null;

    public string? ReadSecret() => ReadLine();

    public void Dispose()
    {
        _output.Dispose();
        _messages.Dispose();
    }
}
