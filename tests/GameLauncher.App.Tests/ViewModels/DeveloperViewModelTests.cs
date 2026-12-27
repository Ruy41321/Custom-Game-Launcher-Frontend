using GameLauncher.App.Services;
using GameLauncher.App.ViewModels;
using GameLauncher.Core.Android;
using GameLauncher.Core.Api;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Models;
using GameLauncher.Core.Platform;
using GameLauncher.Core.Publishing;
using GameLauncher.UI.Services;
using GameLauncher.UI.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GameLauncher.App.Tests.ViewModels;

public sealed class DeveloperViewModelTests
{
    private readonly ICatalogApi _catalog = Substitute.For<ICatalogApi>();
    private readonly IPublishingApi _publishing = Substitute.For<IPublishingApi>();
    private readonly IBuildPublisher _publisher = Substitute.For<IBuildPublisher>();
    private readonly IFolderPicker _folders = Substitute.For<IFolderPicker>();
    private readonly ResourceManagerLocalizationService _localization = new("en");

    private readonly IFilePicker _files = Substitute.For<IFilePicker>();
    private readonly IApkInspector _apks = Substitute.For<IApkInspector>();
    private readonly IImageProvider _images = Substitute.For<IImageProvider>();
    private readonly IServerCapabilityProvider _capabilities =
        Substitute.For<IServerCapabilityProvider>();

    public DeveloperViewModelTests()
    {
        // Arranged in the constructor rather than in the factory: NSubstitute's last stub wins,
        // so a test arranging one of these before building the model would get the factory's
        // answer instead, and the failure would read as the view model ignoring the server.
        _capabilities.GetAsync(Arg.Any<CancellationToken>())
            .Returns(ServerCapabilities.Fallback);

        _catalog.GetPatchNotesAsync(
                Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PatchNote>());

        _publishing.UpdateVersionAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<VersionChanges>(),
                Arg.Any<CancellationToken>())
            .Returns(new GameVersion { Id = "v1", Published = true });
    }

    private DeveloperViewModel CreateViewModel()
    {
        var runtime = Substitute.For<IRuntimePlatform>();
        runtime.Platform.Returns(GamePlatform.Windows);
        runtime.Architecture.Returns(BuildArchitecture.X64);

        var errors = new ApiErrorPresenter(_localization, NullLogger<ApiErrorPresenter>.Instance);

        return new DeveloperViewModel(
            _catalog,
            _publishing,
            _publisher,
            errors,
            _localization,
            runtime,
            _folders,
            _files,
            _apks,
            _capabilities,
            new GameEditorViewModel(_publishing, errors, _localization),
            new GameMediaViewModel(
                _catalog, _publishing, _capabilities, errors, _localization, _files, _images),
            new GameDevlogViewModel(_catalog, _publishing, errors, _localization),
            new ProfileEditorViewModel(
                _publishers, _capabilities, errors, _localization, _files, _images),
            new DeveloperTokensViewModel(
                _tokens, _capabilities, new LauncherConfiguration(), runtime, errors, _localization),
            _images);
    }

    private readonly IPublisherApi _publishers = Substitute.For<IPublisherApi>();
    private readonly IDeveloperTokenApi _tokens = Substitute.For<IDeveloperTokenApi>();

    /// <summary>Null is what an older server gets, which would ignore the field anyway.</summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, GameCategory.Other)]
    public async Task ANewProductSaysWhatItIsWhereTheServerCanTell(
        bool supported, GameCategory? expected)
    {
        OwnsGames();
        if (supported)
        {
            _capabilities.GetAsync(Arg.Any<CancellationToken>()).Returns(new ServerCapabilities
            {
                Catalog = new CatalogCapabilities { Categories = ["game", "other"] },
            });
        }

        _publishing
            .CreateGameAsync(Arg.Any<CreateGameRequest>(), Arg.Any<CancellationToken>())
            .Returns(new Game { Id = "g1", Slug = "tool", Title = "Tool" });
        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);
        model.NewGameTitle = "Tool";
        model.NewGameIsOther = true;

        await model.CreateGameCommand.ExecuteAsync(null);

        Assert.Equal(supported, model.Editor.CanChooseCategory);
        await _publishing.Received(1).CreateGameAsync(
            Arg.Is<CreateGameRequest>(request => request!.Category == expected),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheProfileGivesWayToTheGameChosenAfterIt()
    {
        var game = new Game { Id = "g1", Slug = "tool", Title = "Tool" };
        OwnsGames(game);
        _publishers.GetOwnAsync(Arg.Any<CancellationToken>()).Returns(new PublisherProfile());
        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);

        await model.OpenProfileCommand.ExecuteAsync(null);
        Assert.True(model.IsProfileOpen);
        Assert.False(model.ShowSelectGame);

        model.SelectedGame = game;
        Assert.False(model.IsProfileOpen);
    }

    private void OwnsGames(params Game[] games) =>
        _catalog.GetMyGamesAsync(Arg.Any<GameQuery>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<Game> { Items = games, Total = games.Length });

    private static Game GameNamed(
        string title, GameVisibility visibility = GameVisibility.Draft) => new()
        {
            Id = title,
            Slug = title.ToLowerInvariant(),
            Title = title,
            Visibility = visibility,
        };

    private void Detail(GameDetail detail) =>
        _catalog.GetGameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(detail);

    [Fact]
    public async Task ThePageListsThePublishersOwnGamesIncludingDrafts()
    {
        OwnsGames(GameNamed("Orbital Drift"), GameNamed("Deep Cut", GameVisibility.Public));

        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, model.Games.Count);
        Assert.Contains(model.Games, game => game.Visibility == GameVisibility.Draft);
    }

    [Fact]
    public async Task CreatingAGameAddsItToTheListAndSelectsIt()
    {
        OwnsGames();
        _publishing.CreateGameAsync(Arg.Any<CreateGameRequest>(), Arg.Any<CancellationToken>())
            .Returns(GameNamed("Orbital Drift"));
        Detail(new GameDetail { Game = GameNamed("Orbital Drift") });

        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);

        Assert.False(model.CanCreateGame);
        model.NewGameTitle = "Orbital Drift";
        Assert.True(model.CanCreateGame);

        await model.CreateGameCommand.ExecuteAsync(null);

        Assert.Single(model.Games);
        Assert.Equal("Orbital Drift", model.SelectedGame?.Title);
        Assert.Empty(model.NewGameTitle);
        Assert.Contains("orbital drift", model.StatusMessage!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SelectingAGameShowsItsVersionsAndBuilds()
    {
        OwnsGames(GameNamed("Orbital Drift"));
        Detail(new GameDetail
        {
            Game = GameNamed("Orbital Drift"),
            Versions = [new GameVersion { Id = "v1", Semver = "0.1.0" }],
            Builds = [new GameBuild { Id = "b1", VersionId = "v1", Status = BuildStatus.Ready }],
        });

        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);
        model.SelectedGame = model.Games[0];

        // The selection kicks off a load that is not awaited by the setter.
        await Task.Yield();

        Assert.Single(model.Versions);
        Assert.Single(model.Builds);
        Assert.Equal("v1", model.SelectedVersion?.Id);
    }

    // The dead end note 13 described: a version created without "publish it now" had no route
    // back, so the button that fixes it is worth asserting on rather than assuming.
    [Fact]
    public async Task PublishingAVersionSendsThePatchAndUpdatesTheRow()
    {
        OwnsGames(GameNamed("Orbital Drift"));
        Detail(new GameDetail
        {
            Game = GameNamed("Orbital Drift"),
            Versions = [new GameVersion { Id = "v1", Semver = "0.1.0", Published = false }],
        });
        _publishing.UpdateVersionAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<VersionChanges>(),
                Arg.Any<CancellationToken>())
            .Returns(new GameVersion { Id = "v1", Semver = "0.1.0", Published = true });

        DeveloperViewModel model = await SelectedGameWithVersions();

        Assert.False(model.Versions[0].Published);
        await model.SetVersionPublishedCommand.ExecuteAsync(model.Versions[0]);

        await _publishing.Received(1).UpdateVersionAsync(
            "Orbital Drift",
            "v1",
            Arg.Is<VersionChanges>(changes => changes != null && changes.Published == true),
            Arg.Any<CancellationToken>());
        Assert.True(model.Versions[0].Published);
        Assert.Contains("0.1.0", model.StatusMessage);
    }

    // The same button the other way round. Withdrawing exists because it is the reversible
    // thing next to Delete, and pressing it must not be read as publishing again.
    [Fact]
    public async Task WithdrawingAPublishedVersionSendsTheOppositePatch()
    {
        OwnsGames(GameNamed("Orbital Drift"));
        Detail(new GameDetail
        {
            Game = GameNamed("Orbital Drift"),
            Versions = [new GameVersion { Id = "v1", Semver = "0.1.0", Published = true }],
        });
        _publishing.UpdateVersionAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<VersionChanges>(),
                Arg.Any<CancellationToken>())
            .Returns(new GameVersion { Id = "v1", Semver = "0.1.0", Published = false });

        DeveloperViewModel model = await SelectedGameWithVersions();
        await model.SetVersionPublishedCommand.ExecuteAsync(model.Versions[0]);

        await _publishing.Received(1).UpdateVersionAsync(
            "Orbital Drift",
            "v1",
            Arg.Is<VersionChanges>(changes => changes != null && changes.Published == false),
            Arg.Any<CancellationToken>());
        Assert.False(model.Versions[0].Published);
    }

    // A refused publish must leave the row saying what is actually true on the server, or the
    // next press would send the opposite of what the publisher meant.
    [Fact]
    public async Task ARefusedPublishLeavesTheRowUnchangedAndSaysWhy()
    {
        OwnsGames(GameNamed("Orbital Drift"));
        Detail(new GameDetail
        {
            Game = GameNamed("Orbital Drift"),
            Versions = [new GameVersion { Id = "v1", Semver = "0.1.0", Published = false }],
        });
        _publishing.UpdateVersionAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<VersionChanges>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException(ApiErrorCode.Forbidden, "nope"));

        DeveloperViewModel model = await SelectedGameWithVersions();
        await model.SetVersionPublishedCommand.ExecuteAsync(model.Versions[0]);

        Assert.False(model.Versions[0].Published);
        Assert.False(string.IsNullOrEmpty(model.ErrorMessage));
    }

    [Fact]
    public async Task AVersionCarriesItsOwnBuilds()
    {
        OwnsGames(GameNamed("Orbital Drift"));
        Detail(new GameDetail
        {
            Game = GameNamed("Orbital Drift"),
            Versions = [new GameVersion { Id = "v1", Semver = "0.1.0" }],
            Builds =
            [
                new GameBuild { Id = "b1", VersionId = "v1", Name = "Nightly" },
                new GameBuild
                {
                    Id = "b2",
                    VersionId = "v1",
                    Platform = GamePlatform.Linux,
                    Architecture = BuildArchitecture.Arm64,
                },
                new GameBuild { Id = "b3", VersionId = "other", Name = "Not this one" },
            ],
        });

        DeveloperViewModel model = await SelectedGameWithVersions();

        Assert.Equal(["b1", "b2"], model.Versions[0].Builds.Select(build => build.Id));
    }

    /// <summary>Loads the page and selects the first game, awaiting the load the setter starts.</summary>
    private async Task<DeveloperViewModel> SelectedGameWithVersions()
    {
        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);
        model.SelectedGame = model.Games[0];
        await Task.Yield();
        return model;
    }

    [Fact]
    public async Task PublishingAsksForAVersionADirectoryAndAnExecutable()
    {
        DeveloperViewModel model = await WithSelectedGameAsync([], []);
        Assert.False(model.CanPublish);

        model.BuildDirectory = "/builds/orbital-drift";
        Assert.False(model.CanPublish);
        model.Entrypoint = "Game.exe";
        Assert.True(model.CanPublish);
        Assert.Equal("0.1.0", model.TargetSemver);

        model.NewVersionSemver = " ";
        Assert.False(model.CanPublish);
    }

    private PublishRequest? _published;

    private void Uploads(GameBuild build) =>
        _publisher.PublishAsync(
                Arg.Do<PublishRequest>(request => _published = request),
                Arg.Any<IProgress<PublishProgress>>(),
                Arg.Any<CancellationToken>())
            .Returns(new PublishResult { Build = build });

    private void Creates(GameVersion version) =>
        _publishing.CreateVersionAsync(
                Arg.Any<string>(), Arg.Any<CreateVersionRequest>(), Arg.Any<CancellationToken>())
            .Returns(version);

    private static void FillsIn(DeveloperViewModel model)
    {
        model.BuildDirectory = "/builds";
        model.Entrypoint = "Game.exe";
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnePressMakesTheVersionUploadsTheBuildAndShowsIt(bool visible)
    {
        DeveloperViewModel model = await WithSelectedGameAsync([], []);
        Creates(Version("v1", "0.1.0"));
        Uploads(Build("b1", "v1"));
        _publishing.UpdateVersionAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<VersionChanges>(),
                Arg.Any<CancellationToken>())
            .Returns(Version("v1", "0.1.0") with { Published = true });
        FillsIn(model);
        model.PublishWhenReady = visible;

        await model.PublishCommand.ExecuteAsync(null);

        await _publishing.Received(1).CreateVersionAsync(
            "Orbital Drift",
            Arg.Is<CreateVersionRequest>(request => request!.Semver == "0.1.0" && !request.Publish),
            Arg.Any<CancellationToken>());
        Assert.Equal("v1", _published?.VersionId);
        Assert.Equal(visible, Assert.Single(model.Versions).Published);
        Assert.Single(model.Versions[0].Builds);

        // The form is ready for the next release and cannot send the same files again.
        Assert.True(model.IsNewVersion);
        Assert.Equal("0.1.1", model.TargetSemver);
        Assert.False(model.CanPublish);
    }

    [Theory]
    [InlineData("0.3.0", "0.3.1")]
    [InlineData("1.2", "1.3")]
    [InlineData("4", "5")]
    public async Task TheNumberAfterTheNewestIsSuggested(string newest, string expected)
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", newest)], [Build("b1", "v1")]);

        Assert.True(model.IsNewVersion);
        Assert.Equal(expected, model.TargetSemver);
    }

    [Fact]
    public async Task ANumberAlreadyUsedIsPointedOutBeforeTheUpload()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")], [Build("b1", "v1")]);
        FillsIn(model);

        model.NewVersionSemver = "0.3.0";

        Assert.True(model.IsVersionTaken);
        Assert.False(model.CanPublish);
    }

    private void ServerReplacesBuilds() =>
        _capabilities.GetAsync(Arg.Any<CancellationToken>()).Returns(new ServerCapabilities
        {
            Builds = new BuildCapabilities { Replace = true },
        });

    [Fact]
    public async Task ReplacingIsSaidOnPurposeAndTakesTheOldRowAway()
    {
        ServerReplacesBuilds();
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")],
            [Build("old", "v1"), Build("half", "v1") with { Status = BuildStatus.Uploading, ReplacesBuildId = "old" }]);
        FillsIn(model);
        Uploads(Build("new", "v1"));

        model.AddBuildToCommand.Execute(model.Versions[0]);
        Assert.True(model.CanReplaceHere);
        Assert.False(model.CanPublish);

        model.StartReplacingCommand.Execute(model.Builds[0]);
        Assert.True(model.CanPublish);
        await model.PublishCommand.ExecuteAsync(null);

        Assert.True(_published!.Replace);
        Assert.Null(_published.UnfinishedBuildId);
        Assert.Equal(["new"], model.Versions[0].Builds.Select(build => build.Id));
        Assert.False(model.ReplaceBuild);
    }

    /// <summary>A yes to replacing one build is not a yes to replacing another.</summary>
    [Fact]
    public async Task ChangingTheTargetTakesTheReplacementBack()
    {
        ServerReplacesBuilds();
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")], [Build("b1", "v1"), Build("b2", "v1", GamePlatform.Linux)]);
        FillsIn(model);

        model.StartReplacingCommand.Execute(model.Builds[0]);
        model.BuildPlatform = GamePlatform.Linux;

        Assert.True(model.CanReplaceHere);
        Assert.False(model.IsReplacing);
        Assert.False(model.CanPublish);
    }

    [Fact]
    public async Task TheTokensGiveWayToTheGameAndTakeTheirSecretWithThem()
    {
        OwnsGames(GameNamed("Orbital Drift"));
        _tokens.ListAsync(Arg.Any<CancellationToken>()).Returns([]);
        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);

        await model.OpenTokensCommand.ExecuteAsync(null);
        Assert.True(model.IsTokensOpen);
        Assert.False(model.ShowSelectGame);
        model.Tokens.Secret = "gldev_x";

        model.SelectedGame = model.Games[0];
        Assert.False(model.IsTokensOpen);
        Assert.Null(model.Tokens.Secret);
    }

    [Fact]
    public async Task AnotherAccountSeesNothingOfTheTokens()
    {
        OwnsGames(GameNamed("Orbital Drift"));
        _tokens.ListAsync(Arg.Any<CancellationToken>()).Returns([new DeveloperToken { Name = "script" }]);
        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);
        await model.OpenTokensCommand.ExecuteAsync(null);
        model.Tokens.Secret = "gldev_x";

        model.ResetForAccountChange();

        Assert.False(model.IsTokensOpen);
        Assert.Null(model.Tokens.Secret);
        Assert.Empty(model.Tokens.Tokens);
        Assert.Empty(model.Tokens.Games);
    }

    [Fact]
    public async Task AVersionTakesOneBuildForEachPlatform()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")], [Build("b1", "v1")]);
        FillsIn(model);

        model.AddBuildToCommand.Execute(model.Versions[0]);
        Assert.True(model.IsPlatformTaken);
        Assert.False(model.CanPublish);

        model.BuildPlatform = GamePlatform.Linux;
        Assert.False(model.IsPlatformTaken);
        Assert.True(model.CanPublish);
    }

    // The server keeps the build of an upload that stopped and refuses a second one, so trying
    // again has to go on with it instead of making another.
    [Fact]
    public async Task AnUploadThatStoppedIsTakenUpAgainOnTheSameVersion()
    {
        DeveloperViewModel model = await WithSelectedGameAsync([], []);
        Creates(Version("v1", "0.1.0"));
        FillsIn(model);
        _publisher.PublishAsync(
                Arg.Any<PublishRequest>(),
                Arg.Any<IProgress<PublishProgress>>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException(ApiErrorCode.Network, "gone"));
        Detail(new GameDetail
        {
            Game = GameNamed("Orbital Drift"),
            Versions = [Version("v1", "0.1.0")],
            Builds = [Build("b1", "v1") with { Status = BuildStatus.Uploading }],
        });

        await model.PublishCommand.ExecuteAsync(null);
        Assert.NotNull(model.ErrorMessage);
        Assert.False(model.Versions[0].Published);
        Assert.False(model.Versions[0].HasReadyBuild);
        Assert.True(model.CanPublish);

        Uploads(Build("b1", "v1"));
        model.PublishWhenReady = false;
        await model.PublishCommand.ExecuteAsync(null);

        Assert.Equal("b1", _published?.UnfinishedBuildId);
        Assert.Equal(BuildStatus.Ready, Assert.Single(model.Versions[0].Builds).Status);
        await _publishing.Received(1).CreateVersionAsync(
            Arg.Any<string>(), Arg.Any<CreateVersionRequest>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("1.2.0", false, "1.2.0")]
    [InlineData("1.1.0", true, "1.2.0")]
    public async Task AnApkChoosesItsOwnVersion(string existing, bool isNew, string target)
    {
        Picks("/out/game.apk");
        _apks.InspectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Apk());
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", existing)], [Build("b1", "v1")]);
        model.BuildPlatform = GamePlatform.Android;

        await model.ChooseApkCommand.ExecuteAsync(null);

        Assert.Equal(isNew, model.IsNewVersion);
        Assert.Equal(target, model.TargetSemver);
        Assert.True(model.CanPublish);
    }

    // A build almost always has one obvious executable, and typing its name again is a chance
    // to get it wrong in a way that only shows up after the upload.
    [Fact]
    public async Task ChoosingADirectoryWithOneExecutableFillsInTheEntrypoint()
    {
        using var directory = new TemporaryDirectory();
        await File.WriteAllTextAsync(
            Path.Combine(directory.Path, "Game.exe"),
            "the executable",
            TestContext.Current.CancellationToken);

        _folders.PickAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(directory.Path);

        DeveloperViewModel model = CreateViewModel();
        await model.ChooseDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(directory.Path, model.BuildDirectory);
        Assert.Equal("Game.exe", model.Entrypoint);
    }

    [Fact]
    public async Task WhatAnEnginePutsBesideTheGameIsNotTheGame()
    {
        using var directory = new TemporaryDirectory();
        foreach (string name in new[] { "Game.exe", "UnityCrashHandler64.exe" })
        {
            await File.WriteAllTextAsync(
                Path.Combine(directory.Path, name), "a", TestContext.Current.CancellationToken);
        }

        _folders.PickAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(directory.Path);
        DeveloperViewModel model = CreateViewModel();
        model.Entrypoint = "FromAnotherFolder.exe";
        await model.ChooseDirectoryCommand.ExecuteAsync(null);

        Assert.Equal("Game.exe", model.Entrypoint);
    }

    [Fact]
    public async Task TwoExecutablesLeaveTheChoiceToThePublisher()
    {
        using var directory = new TemporaryDirectory();
        await File.WriteAllTextAsync(
            Path.Combine(directory.Path, "Game.exe"), "a", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(directory.Path, "Editor.exe"), "b", TestContext.Current.CancellationToken);

        _folders.PickAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(directory.Path);

        DeveloperViewModel model = CreateViewModel();
        await model.ChooseDirectoryCommand.ExecuteAsync(null);

        Assert.Empty(model.Entrypoint);
    }

    [Fact]
    public async Task CancellingTheDialogChangesNothing()
    {
        _folders.PickAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((string?)null);

        DeveloperViewModel model = CreateViewModel();
        model.BuildDirectory = "/kept";
        await model.ChooseDirectoryCommand.ExecuteAsync(null);

        Assert.Equal("/kept", model.BuildDirectory);
    }

    [Fact]
    public async Task PublishingSendsWhatTheFormSaysAndReportsWhatItCost()
    {
        OwnsGames(GameNamed("Orbital Drift"));
        Detail(new GameDetail
        {
            Game = GameNamed("Orbital Drift"),
            Versions = [new GameVersion { Id = "v1", Semver = "0.1.0" }],
        });

        PublishRequest? asked = null;
        _publisher
            .PublishAsync(
                Arg.Do<PublishRequest>(request => asked = request),
                Arg.Any<IProgress<PublishProgress>>(),
                Arg.Any<CancellationToken>())
            .Returns(new PublishResult
            {
                Build = new GameBuild
                {
                    Id = "b1",
                    VersionId = "v1",
                    Name = "Nightly",
                    Status = BuildStatus.Ready,
                },
                UploadedBytes = 1_048_576,
                BlobsUploaded = 1,
                BlobsAlreadyPresent = 3,
            });

        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);
        model.SelectedGame = model.Games[0];
        await Task.Yield();

        model.BuildName = "  Nightly  ";
        model.BuildDirectory = "/builds/orbital-drift";
        model.Entrypoint = "Game.exe";
        model.LaunchArgs = "--fullscreen";
        model.BuildPlatform = GamePlatform.Linux;

        await model.PublishCommand.ExecuteAsync(null);

        Assert.Equal("v1", asked?.VersionId);
        Assert.Equal("Nightly", asked?.Name);
        Assert.Equal("Game.exe", asked?.Entrypoint);
        Assert.Equal("--fullscreen", asked?.LaunchArgs);
        Assert.Equal(GamePlatform.Linux, asked?.Platform);

        Assert.Single(model.Builds);
        Assert.Null(model.Progress);
        Assert.Contains("1 MB", model.StatusMessage!, StringComparison.Ordinal);
        Assert.Contains("3", model.StatusMessage!, StringComparison.Ordinal);

        // The name is cleared, because the next build is a different one and inheriting the
        // last label is how two builds end up called the same thing by accident.
        Assert.Equal(string.Empty, model.BuildName);

        // And the version above has just gained a build, without the list being rebuilt.
        Assert.Single(model.Versions[0].Builds);
    }

    // A packaging failure is local and specific, and saying which rule was broken is the
    // difference between fixing it and guessing.
    [Fact]
    public async Task APackagingFailureSaysWhichRuleWasBroken()
    {
        OwnsGames(GameNamed("Orbital Drift"));
        Detail(new GameDetail
        {
            Game = GameNamed("Orbital Drift"),
            Versions = [new GameVersion { Id = "v1", Semver = "0.1.0" }],
        });

        _publisher
            .PublishAsync(
                Arg.Any<PublishRequest>(),
                Arg.Any<IProgress<PublishProgress>>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new PublishingException(
                PublishFailure.EntrypointMissing, "Game.exe is not one of the files."));

        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);
        model.SelectedGame = model.Games[0];
        await Task.Yield();

        model.BuildDirectory = "/builds";
        model.Entrypoint = "Game.exe";
        await model.PublishCommand.ExecuteAsync(null);

        Assert.Contains(
            "The executable is not one of the files being published.",
            model.ErrorMessage!,
            StringComparison.Ordinal);
        Assert.Null(model.Progress);
    }

    [Fact]
    public async Task ARefusedCreationIsReportedThroughTheUsualPresenter()
    {
        OwnsGames();
        _publishing.CreateGameAsync(Arg.Any<CreateGameRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException(ApiErrorCode.Conflict, "slug taken"));

        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);
        model.NewGameTitle = "Orbital Drift";

        await model.CreateGameCommand.ExecuteAsync(null);

        Assert.Equal(_localization.Translate("Error.Conflict"), model.ErrorMessage);
        Assert.Empty(model.Games);
    }

    [Fact]
    public void ThePlatformDefaultsToTheMachineDoingThePublishing()
    {
        DeveloperViewModel model = CreateViewModel();

        Assert.Equal(GamePlatform.Windows, model.BuildPlatform);
        Assert.Equal(BuildArchitecture.X64, model.Architecture);
    }

    // --- deleting a build or a version -------------------------------------------------------

    private static GameVersion Version(string id, string semver) =>
        new() { Id = id, Semver = semver };

    private static GameBuild Build(
        string id, string versionId, GamePlatform platform = GamePlatform.Windows) =>
        new()
        {
            Id = id,
            VersionId = versionId,
            Platform = platform,
            Architecture = BuildArchitecture.X64,
            Status = BuildStatus.Ready,
        };

    private async Task<DeveloperViewModel> WithSelectedGameAsync(
        IReadOnlyList<GameVersion> versions, IReadOnlyList<GameBuild> builds)
    {
        Game game = GameNamed("Orbital Drift");
        OwnsGames(game);
        Detail(new GameDetail { Game = game, Versions = versions, Builds = builds });

        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);
        model.SelectedGame = game;

        // OnSelectedGameChanged starts the load without awaiting it, and there is no
        // SynchronizationContext here, so the continuation has to be given a turn.
        await Task.Yield();
        return model;
    }

    // Nothing may be sent on the first click: that is the whole point of arming a deletion.
    [Fact]
    public async Task AskingToDeleteABuildSendsNothingUntilItIsConfirmed()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")], [Build("b1", "v1")]);

        model.AskToDeleteBuildCommand.Execute(model.Builds[0]);

        Assert.True(model.HasPendingDeletion);
        await _publishing.DidNotReceive()
            .DeleteBuildAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // The prompt has to name which build, or four rows of "Ready" are indistinguishable.
    [Fact]
    public async Task ThePromptForABuildNamesTheVersionThePlatformAndTheArchitecture()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")], [Build("b1", "v1")]);

        model.AskToDeleteBuildCommand.Execute(model.Builds[0]);

        string prompt = model.PendingDeletion!.Prompt;
        Assert.Contains("0.3.0", prompt, StringComparison.Ordinal);
        Assert.Contains("Windows", prompt, StringComparison.Ordinal);
        Assert.Contains("X64", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfirmingRemovesTheBuildFromTheListAndSaysWhatItGaveBack()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")], [Build("b1", "v1")]);

        model.AskToDeleteBuildCommand.Execute(model.Builds[0]);
        await model.ConfirmDeletionCommand.ExecuteAsync(null);

        await _publishing.Received(1).DeleteBuildAsync("b1", Arg.Any<CancellationToken>());
        Assert.Empty(model.Builds);
        Assert.False(model.HasPendingDeletion);
        Assert.Equal(_localization.Translate("Publish.BuildDeleted"), model.StatusMessage);
    }

    [Fact]
    public async Task ChangingYourMindSendsNothingAndClearsThePrompt()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")], [Build("b1", "v1")]);

        model.AskToDeleteBuildCommand.Execute(model.Builds[0]);
        model.CancelDeletionCommand.Execute(null);

        Assert.False(model.HasPendingDeletion);
        Assert.Single(model.Builds);
        await _publishing.DidNotReceive()
            .DeleteBuildAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // A version is a container, and somebody clicking a row labelled "0.3.0" has no way to know
    // how much goes with it unless the prompt says so.
    [Fact]
    public async Task ThePromptForAVersionSaysHowManyBuildsGoWithIt()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")],
            [Build("b1", "v1"), Build("b2", "v1", GamePlatform.Linux)]);

        model.AskToDeleteVersionCommand.Execute(model.Versions[0]);

        Assert.Contains("0.3.0", model.PendingDeletion!.Prompt, StringComparison.Ordinal);
        Assert.Contains("2", model.PendingDeletion.Prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeletingAVersionTakesItsBuildsOutOfTheListToo()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0"), Version("v2", "0.4.0")],
            [Build("b1", "v1"), Build("b2", "v2")]);

        model.AskToDeleteVersionCommand.Execute(
            model.Versions.First(version => version.Id == "v1"));
        await model.ConfirmDeletionCommand.ExecuteAsync(null);

        await _publishing.Received(1)
            .DeleteVersionAsync("Orbital Drift", "v1", Arg.Any<CancellationToken>());
        Assert.Single(model.Versions);
        Assert.Single(model.Builds);
        Assert.Equal("b2", model.Builds[0].Id);
    }

    // A resource the caller may not see is a 404 server-side, and it must not be presented as a
    // permissions problem — the server refuses to confirm the thing exists, and so does this.
    [Fact]
    public async Task ARefusedDeletionIsReportedAsUnavailableAndLeavesTheListAlone()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")], [Build("b1", "v1")]);

        _publishing.DeleteBuildAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException(ApiErrorCode.NotFound, "no such build"));

        model.AskToDeleteBuildCommand.Execute(model.Builds[0]);
        await model.ConfirmDeletionCommand.ExecuteAsync(null);

        Assert.Equal(_localization.Translate("Error.NotFound"), model.ErrorMessage);
        Assert.Single(model.Builds);
    }

    // --- the children ------------------------------------------------------------------------

    [Fact]
    public async Task SelectingAGameFillsTheEditorTheArtworkAndTheDevlog()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")], [Build("b1", "v1")]);

        Assert.True(model.Editor.HasGame);
        Assert.True(model.Artwork.HasGame);
        Assert.True(model.Devlog.HasGame);
        Assert.Equal("Orbital Drift", model.Editor.Title);

        // The devlog needs the versions so an entry can name one.
        Assert.Single(model.Devlog.Versions);
    }

    // Saving an edit is not the publisher picking another game, so it must not refetch the
    // detail, reload three children and wipe the message they have not read yet.
    [Fact]
    public async Task SavingAnEditUpdatesTheListWithoutReloadingTheGame()
    {
        DeveloperViewModel model = await WithSelectedGameAsync([], []);

        _publishing.UpdateGameAsync(
                Arg.Any<string>(), Arg.Any<GameChanges>(), Arg.Any<CancellationToken>())
            .Returns(GameNamed("Orbital Drift") with { Title = "Orbital Drift II" });

        _catalog.ClearReceivedCalls();

        model.Editor.Title = "Orbital Drift II";
        await model.Editor.SaveCommand.ExecuteAsync(null);
        await Task.Yield();

        Assert.Equal("Orbital Drift II", model.Games[0].Title);
        await _catalog.DidNotReceive()
            .GetGameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // --- deleting the whole game -----------------------------------------------------------

    [Fact]
    public async Task AskingToDeleteAGameSendsNothingUntilItIsConfirmed()
    {
        DeveloperViewModel model = await WithSelectedGameAsync([Version("v1", "0.3.0")], []);

        model.AskToDeleteGameCommand.Execute(model.Selected!.Game);

        Assert.True(model.HasPendingDeletion);
        await _publishing.DidNotReceive()
            .DeleteGameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The prompt carries what the other two do not: the server allows this while other people
    /// hold the game in their library, so nobody refuses it on their behalf and the sentence is
    /// the only warning there is. It also names the reversible alternative, which is what
    /// somebody in this position usually meant.
    /// </summary>
    [Fact]
    public async Task ThePromptForAGameSaysWhoElseItAffectsAndOffersDraftInstead()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0"), Version("v2", "0.2.0")], [Build("b1", "v1")]);

        model.AskToDeleteGameCommand.Execute(model.Selected!.Game);

        string prompt = model.PendingDeletion!.Prompt;
        Assert.Contains("Orbital Drift", prompt, StringComparison.Ordinal);
        Assert.Contains("2 version(s)", prompt, StringComparison.Ordinal);
        Assert.Contains("installed", prompt, StringComparison.Ordinal);
        Assert.Contains("draft", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfirmingRemovesTheGameAndEverythingItWasShowing()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")], [Build("b1", "v1")]);

        model.AskToDeleteGameCommand.Execute(model.Selected!.Game);
        await model.ConfirmDeletionCommand.ExecuteAsync(null);

        await _publishing.Received(1)
            .DeleteGameAsync("Orbital Drift", Arg.Any<CancellationToken>());

        Assert.Empty(model.Games);
        Assert.Null(model.Selected);
        Assert.Null(model.SelectedGame);
        Assert.Empty(model.Versions);
        Assert.Empty(model.Builds);
        Assert.False(model.Editor.HasGame);

        // The three tabs are one selection. Leaving the artwork and the devlog of a game that
        // no longer exists is how a publisher edits the alt text of a deleted picture.
        Assert.False(model.Artwork.HasGame);
        Assert.False(model.Devlog.HasGame);
        Assert.Empty(model.Devlog.Entries);
        Assert.Empty(model.Devlog.Versions);
    }

    // --- what a page keeps across accounts (D70) ---------------------------------------------

    // The page the complaint was made about: after a sign-out and a sign-in the dashboard was
    // still showing the previous account's game, list, selection and forms.
    [Fact]
    public async Task NothingOfAPublishersWorkSurvivesAChangeOfAccount()
    {
        DeveloperViewModel model = await WithSelectedGameAsync(
            [Version("v1", "0.3.0")], [Build("b1", "v1")]);

        model.NewGameTitle = "Something half typed";
        model.BuildDirectory = "/home/somebody/build";

        model.ResetForAccountChange();

        Assert.Empty(model.Games);
        Assert.Null(model.Selected);
        Assert.Null(model.SelectedGame);
        Assert.Empty(model.Versions);
        Assert.Empty(model.Builds);
        Assert.False(model.Editor.HasGame);
        Assert.False(model.Artwork.HasGame);
        Assert.False(model.Devlog.HasGame);
        Assert.Empty(model.NewGameTitle);
        Assert.Empty(model.BuildDirectory);
    }

    // Clearing the selection rather than letting the list pick the next row: the tabs below
    // would otherwise silently start showing somebody's other title.
    [Fact]
    public async Task DeletingOneOfTwoGamesSelectsNeither()
    {
        Game first = GameNamed("Orbital Drift");
        Game second = GameNamed("Deep Cut");
        OwnsGames(first, second);
        Detail(new GameDetail { Game = first });

        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);
        model.SelectedGame = first;
        await Task.Yield();

        model.AskToDeleteGameCommand.Execute(first);
        await model.ConfirmDeletionCommand.ExecuteAsync(null);

        Assert.Single(model.Games);
        Assert.Equal("Deep Cut", model.Games[0].Title);
        Assert.Null(model.SelectedGame);
    }

    [Fact]
    public async Task ChangingYourMindAboutAGameLeavesItWhereItWas()
    {
        DeveloperViewModel model = await WithSelectedGameAsync([Version("v1", "0.3.0")], []);

        model.AskToDeleteGameCommand.Execute(model.Selected!.Game);
        model.CancelDeletionCommand.Execute(null);

        Assert.False(model.HasPendingDeletion);
        Assert.Single(model.Games);
        Assert.NotNull(model.Selected);
        await _publishing.DidNotReceive()
            .DeleteGameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ARefusedGameDeletionLeavesTheListAlone()
    {
        DeveloperViewModel model = await WithSelectedGameAsync([], []);
        _publishing.DeleteGameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException(ApiErrorCode.Forbidden, "not yours"));

        model.AskToDeleteGameCommand.Execute(model.Selected!.Game);
        await model.ConfirmDeletionCommand.ExecuteAsync(null);

        Assert.NotNull(model.ErrorMessage);
        Assert.Single(model.Games);
        Assert.NotNull(model.Selected);
    }

    // --- opening the game's own page -----------------------------------------------------------

    // This page shows the boxes a publisher filled in; only the game page shows what they add up
    // to. The slug is what travels — a URL, a message to a tester — so it is what is raised.
    [Fact]
    public async Task OpeningTheGamePageAsksForTheSelectedGameBySlug()
    {
        DeveloperViewModel model = await WithSelectedGameAsync([], []);

        string? asked = null;
        model.GameSelected += (_, idOrSlug) => asked = idOrSlug;

        model.OpenGamePageCommand.Execute(null);

        Assert.Equal("orbital drift", asked);
    }

    // A draft is exactly the case this exists for: the server serves the detail to whoever may
    // edit the game, so a publisher can read their own unreleased page before anybody else can.
    [Fact]
    public async Task TheGamePageIsOfferedForADraftToo()
    {
        DeveloperViewModel model = await WithSelectedGameAsync([], []);

        Assert.Equal(GameVisibility.Draft, model.Selected!.Game.Visibility);
        Assert.True(model.CanOpenGamePage);
    }

    // A game whose slug the server has not derived is still openable, by id.
    [Fact]
    public async Task AGameWithNoSlugIsOpenedByItsId()
    {
        var unslugged = new Game { Id = "g-77", Slug = string.Empty, Title = "Untitled" };
        OwnsGames(unslugged);
        Detail(new GameDetail { Game = unslugged });

        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);
        model.SelectedGame = unslugged;
        await Task.Yield();

        string? asked = null;
        model.GameSelected += (_, idOrSlug) => asked = idOrSlug;
        model.OpenGamePageCommand.Execute(null);

        Assert.Equal("g-77", asked);
    }

    [Fact]
    public void WithNoGameSelectedThereIsNothingToOpen()
    {
        DeveloperViewModel model = CreateViewModel();

        bool raised = false;
        model.GameSelected += (_, _) => raised = true;
        model.OpenGamePageCommand.Execute(null);

        Assert.False(model.CanOpenGamePage);
        Assert.False(raised);
    }

    // --- android ---------------------------------------------------------------------------

    private static ApkInfo Apk(bool debugKey = false) => new()
    {
        Package = new AndroidPackage
        {
            PackageName = "com.example.game",
            VersionCode = 12,
            MinSdk = 26,
            TargetSdk = 35,
        },
        VersionName = "1.2.0",
        SignedWithDebugKey = debugKey,
    };

    private void Picks(string path) =>
        _files.PickPathAsync(
                Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(path);

    [Fact]
    public async Task AndroidIsOfferedOnlyByAServerThatAcceptsIt()
    {
        OwnsGames();
        DeveloperViewModel model = CreateViewModel();

        await model.LoadAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(GamePlatform.Android, model.Platforms);

        _capabilities.GetAsync(Arg.Any<CancellationToken>()).Returns(new ServerCapabilities
        {
            Builds = new BuildCapabilities { Platforms = ["windows", "android"] },
        });
        await model.LoadAsync(TestContext.Current.CancellationToken);
        await model.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Single(model.Platforms, GamePlatform.Android);
    }

    [Fact]
    public async Task AChosenApkIsDescribedAndPublishedAsOneFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "out", "game.apk");
        Picks(path);
        _apks.InspectAsync(path, Arg.Any<CancellationToken>()).Returns(Apk());
        Detail(new GameDetail
        {
            Game = GameNamed("Orbital Drift"),
            Versions = [new GameVersion { Id = "v1", Semver = "1.2.0" }],
        });
        _publisher.PublishAsync(
                Arg.Any<PublishRequest>(),
                Arg.Any<IProgress<PublishProgress>>(),
                Arg.Any<CancellationToken>())
            .Returns(new PublishResult { Build = new GameBuild { Id = "b1", VersionId = "v1" } });

        DeveloperViewModel model = CreateViewModel();
        model.SelectedGame = GameNamed("Orbital Drift");
        await Task.Yield();
        model.BuildPlatform = GamePlatform.Android;
        Assert.False(model.CanPublish);

        await model.ChooseApkCommand.ExecuteAsync(null);

        Assert.Equal(
            "com.example.game, version 1.2.0 (code 12), Android 8 or later", model.ApkSummary);
        Assert.False(model.ShowApkDebugKeyWarning);
        Assert.True(model.CanPublish);

        await model.PublishCommand.ExecuteAsync(null);

        await _publisher.Received(1).PublishAsync(
            Arg.Is<PublishRequest>(request =>
                request!.Platform == GamePlatform.Android
                && request.Architecture == BuildArchitecture.Arm64
                && request.Directory == Path.GetDirectoryName(path)
                && request.Entrypoint == "game.apk"),
            Arg.Any<IProgress<PublishProgress>>(),
            Arg.Any<CancellationToken>());
        Assert.Null(model.Apk);
    }

    [Fact]
    public async Task ADebugKeyIsPointedOut()
    {
        Picks("/out/game.apk");
        _apks.InspectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Apk(true));
        DeveloperViewModel model = CreateViewModel();
        model.BuildPlatform = GamePlatform.Android;

        await model.ChooseApkCommand.ExecuteAsync(null);

        Assert.True(model.ShowApkDebugKeyWarning);
    }

    [Theory]
    [InlineData(ApkProblem.NotAnApk, "not a readable")]
    [InlineData(ApkProblem.Incomplete, "universal APK")]
    [InlineData(ApkProblem.NotSigned, "not signed")]
    [InlineData(ApkProblem.WrongArchitecture, "arm64")]
    public async Task AnUnusableApkSaysWhatToDoAndCannotBePublished(
        ApkProblem problem, string expected)
    {
        Picks("/out/game.apk");
        _apks.InspectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApkException(problem, "detail"));
        DeveloperViewModel model = CreateViewModel();
        model.BuildPlatform = GamePlatform.Android;

        await model.ChooseApkCommand.ExecuteAsync(null);

        Assert.Contains(expected, model.ErrorMessage, StringComparison.Ordinal);
        Assert.False(model.CanPublish);
    }

    [Fact]
    public async Task TheListBesideThePageFollowsTheSelection()
    {
        OwnsGames(GameNamed("Orbital Drift"), GameNamed("Deep Cut"));
        Detail(new GameDetail());
        DeveloperViewModel model = CreateViewModel();
        await model.LoadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, model.Products.Count);

        model.StartGameCommand.Execute(null);
        Assert.True(model.IsCreatingGame);
        Assert.False(model.ShowGame);

        model.SelectProductCommand.Execute(model.Products[1]);

        Assert.False(model.IsCreatingGame);
        Assert.Equal("Deep Cut", model.SelectedGame?.Title);
        Assert.Equal("Deep Cut", Assert.Single(model.Products, product => product.IsSelected).Title);
        Assert.Same(model.Products[1], model.SelectedProduct);
    }

    [Fact]
    public async Task ANewCoverReachesTheListWithoutReloadingIt()
    {
        DeveloperViewModel model = await WithSelectedGameAsync([], []);
        Detail(new GameDetail
        {
            Game = model.SelectedGame!,
            Media = [new GameMedia { Id = "m1", Kind = MediaKind.Cover, Url = "https://f/new.png" }],
        });
        _publishing
            .UploadMediaAsync(
                Arg.Any<string>(), Arg.Any<MediaUpload>(), Arg.Any<CancellationToken>())
            .Returns(new GameMedia { Id = "m1", Kind = MediaKind.Cover, Url = "https://f/new.png" });
        _files.PickAsync(
                Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new PickedFile(
                "c.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]));

        await model.Artwork.UploadAsCommand.ExecuteAsync(MediaKind.Cover);

        Assert.Equal("https://f/new.png", Assert.Single(model.Products).Game.CoverUrl);
        Assert.Equal("https://f/new.png", model.SelectedGame?.CoverUrl);
    }
}
