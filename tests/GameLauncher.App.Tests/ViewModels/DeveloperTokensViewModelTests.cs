using GameLauncher.App.ViewModels;
using GameLauncher.Core.Api;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Models;
using GameLauncher.Core.Platform;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GameLauncher.App.Tests.ViewModels;

public sealed class DeveloperTokensViewModelTests
{
    private readonly IDeveloperTokenApi _tokens = Substitute.For<IDeveloperTokenApi>();
    private readonly IServerCapabilityProvider _capabilities = Substitute.For<IServerCapabilityProvider>();
    private readonly Game _first = new() { Id = "g1", Title = "First" };
    private readonly Game _second = new() { Id = "g2", Title = "Second" };
    private readonly IRuntimePlatform _platform = Substitute.For<IRuntimePlatform>();
    private DeveloperToolsConfiguration _tools = new();
    private CreateDeveloperTokenRequest? _requested;

    public DeveloperTokensViewModelTests()
    {
        _capabilities.GetAsync(Arg.Any<CancellationToken>()).Returns(new ServerCapabilities
        {
            DeveloperTokens = new DeveloperTokenCapabilities
            {
                Scopes = [.. TokenScopes.All, "something.newer"],
                DefaultLifetimeDays = 90,
                MaxLifetimeDays = 366,
            },
        });
        _tokens.ListAsync(Arg.Any<CancellationToken>()).Returns([]);
        _tokens.CreateAsync(
                Arg.Do<CreateDeveloperTokenRequest>(request => _requested = request),
                Arg.Any<CancellationToken>())
            .Returns(new CreatedDeveloperToken { Id = "t1", Secret = "gldev_secret" });
    }

    private async Task<DeveloperTokensViewModel> LoadAsync(Game? selected = null)
    {
        var localization = new ResourceManagerLocalizationService("en");
        var model = new DeveloperTokensViewModel(
            _tokens,
            _capabilities,
            new LauncherConfiguration { DeveloperTools = _tools },
            _platform,
            new ApiErrorPresenter(localization, NullLogger<ApiErrorPresenter>.Instance),
            localization);
        await model.LoadAsync([_first, _second], selected, TestContext.Current.CancellationToken);
        return model;
    }

    private static string[] Chosen(DeveloperTokensViewModel model) =>
        [.. model.Scopes.Where(scope => scope.IsSelected).Select(scope => scope.Name)];

    [Theory]
    [InlineData(GamePlatform.Windows, "https://example.test/win.zip")]
    [InlineData(GamePlatform.Linux, "https://example.test/linux.tar.gz")]
    public async Task OffersTheToolForThisSystemAndAMessageForAnAi(GamePlatform platform, string expected)
    {
        _platform.Platform.Returns(platform);
        _tools = new DeveloperToolsConfiguration
        {
            WindowsUrl = "https://example.test/win.zip",
            LinuxUrl = "https://example.test/linux.tar.gz",
            GuideUrl = "https://example.test/guide.md",
        };

        DeveloperTokensViewModel model = await LoadAsync();

        Assert.Equal(expected, model.ToolLink?.AbsoluteUri);
        Assert.Contains("https://example.test/guide.md", model.GuideRequest, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("gldev.zip")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    public async Task OffersNothingWithoutAnAddressForABrowser(string? address)
    {
        _platform.Platform.Returns(GamePlatform.Windows);
        _tools = new DeveloperToolsConfiguration { WindowsUrl = address, GuideUrl = address };

        DeveloperTokensViewModel model = await LoadAsync();

        Assert.False(model.HasTool);
        Assert.False(model.HasGuide);
        Assert.Null(model.GuideRequest);
    }

    [Fact]
    public async Task StartsFromTheNarrowestChoice()
    {
        DeveloperTokensViewModel model = await LoadAsync(_second);

        Assert.Equal([TokenScopes.Read, TokenScopes.UploadBuilds], Chosen(model));
        Assert.False(model.AllGames);
        Assert.Equal(["g2"], model.Games.Where(game => game.IsSelected).Select(game => game.Game.Id));
        Assert.Equal(90, model.Lifetime!.Days);
        Assert.Equal(TokenScopes.All.Count, model.Scopes.Count);
        Assert.False(model.CanCreate);
    }

    [Fact]
    public async Task ThePresetAndTheBoxesAlwaysAgree()
    {
        DeveloperTokensViewModel model = await LoadAsync(_first);

        model.Preset = TokenPreset.Everything;
        Assert.All(model.Scopes, scope => Assert.True(scope.IsSelected));

        model.Scopes.Single(scope => scope.Name == TokenScopes.Delete).IsSelected = false;
        Assert.Equal(TokenPreset.Custom, model.Preset);
        Assert.Equal(TokenScopes.All.Count - 1, Chosen(model).Length);

        foreach (TokenScopeOption scope in model.Scopes)
        {
            scope.IsSelected = scope.Name
                is TokenScopes.Read or TokenScopes.UploadBuilds or TokenScopes.PublishVersions;
        }

        Assert.Equal(TokenPreset.PublishBuilds, model.Preset);
    }

    [Fact]
    public async Task ATokenNeedsAGameUnlessItMayMakeOne()
    {
        DeveloperTokensViewModel model = await LoadAsync();
        model.Name = "script";
        Assert.False(model.CanCreate);

        model.Scopes.Single(scope => scope.Name == TokenScopes.CreateGames).IsSelected = true;
        Assert.True(model.CanCreate);
    }

    [Fact]
    public async Task TheSecretIsShownOnceAndPutAway()
    {
        DeveloperTokensViewModel model = await LoadAsync(_first);
        model.StartCommand.Execute(null);
        model.Name = "  build script ";

        await model.CreateCommand.ExecuteAsync(null);

        Assert.Equal("build script", _requested!.Name);
        Assert.Equal(["g1"], _requested.GameIds);
        Assert.Equal(90, _requested.ExpiresInDays);
        Assert.Equal("gldev_secret", model.Secret);
        Assert.False(model.IsCreating);

        model.ForgetSecretCommand.Execute(null);
        Assert.False(model.HasSecret);
    }

    /// <summary>Nobody can show it again, so a list that fails to load must not hide it.</summary>
    [Fact]
    public async Task TheSecretSurvivesAListThatDoesNotLoad()
    {
        DeveloperTokensViewModel model = await LoadAsync(_first);
        model.Name = "script";
        _tokens.ListAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException(ApiErrorCode.Network, "down"));

        await model.CreateCommand.ExecuteAsync(null);

        Assert.Equal("gldev_secret", model.Secret);
        Assert.NotNull(model.ErrorMessage);
    }

    [Fact]
    public async Task AllGamesNamesNone()
    {
        DeveloperTokensViewModel model = await LoadAsync(_first);
        model.Name = "script";
        model.GamesIndex = 1;

        await model.CreateCommand.ExecuteAsync(null);

        Assert.True(_requested!.AllGames);
        Assert.Empty(_requested.GameIds);
    }

    [Fact]
    public async Task RevokingTakesTwoPresses()
    {
        _tokens.ListAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new DeveloperToken { Id = "gone", Status = DeveloperTokenStatus.Revoked },
            new DeveloperToken { Id = "t1", Name = "script", Status = DeveloperTokenStatus.Active },
        ]);
        DeveloperTokensViewModel model = await LoadAsync();
        DeveloperTokenRow row = model.Tokens[0];
        Assert.Equal("t1", row.Token.Id);
        Assert.False(model.Tokens[1].IsActive);

        model.AskToRevokeCommand.Execute(row);
        Assert.True(row.IsConfirming);
        await _tokens.DidNotReceive().RevokeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());

        await model.RevokeCommand.ExecuteAsync(row);
        await _tokens.Received(1).RevokeAsync("t1", Arg.Any<CancellationToken>());
        Assert.Contains("script", model.StatusMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("it")]
    [InlineData("fr")]
    public void EveryScopeAndPresetHasItsWords(string language)
    {
        var localization = new ResourceManagerLocalizationService(language);
        string[] keys =
        [
            .. TokenScopes.All.Select(scope => "TokenScope." + scope),
            .. Enum.GetNames<TokenPreset>().Select(preset => "TokenPreset." + preset),
        ];

        Assert.All(keys, key =>
        {
            Assert.DoesNotContain(key, localization.Translate(key), StringComparison.Ordinal);
            Assert.DoesNotContain(key, localization.Translate(key + ".Hint"), StringComparison.Ordinal);
        });
    }
}
