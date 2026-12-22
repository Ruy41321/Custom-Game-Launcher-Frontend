using GameLauncher.App.Services;
using GameLauncher.App.ViewModels;
using GameLauncher.Core.Api;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Models;
using GameLauncher.Core.Platform;
using GameLauncher.UI.Services;
using GameLauncher.UI.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GameLauncher.App.Tests.ViewModels;

/// <summary>The list, the page, and the editor of the page.</summary>
public sealed class PublisherViewModelTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1];

    private readonly IPublisherApi _publishers = Substitute.For<IPublisherApi>();
    private readonly IServerCapabilityProvider _capabilities =
        Substitute.For<IServerCapabilityProvider>();
    private readonly IFilePicker _files = Substitute.For<IFilePicker>();
    private readonly IImageProvider _images = Substitute.For<IImageProvider>();
    private readonly ResourceManagerLocalizationService _localization = new("en");
    private readonly ApiErrorPresenter _errors;

    public PublisherViewModelTests()
    {
        _errors = new ApiErrorPresenter(_localization, NullLogger<ApiErrorPresenter>.Instance);

        _capabilities.GetAsync(Arg.Any<CancellationToken>()).Returns(new ServerCapabilities
        {
            Publishers = new PublisherCapabilities { MaxBioLength = 10 },
        });
        _publishers.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Studio with { Id = call.ArgAt<string>(0) });
        _publishers
            .GetProductsAsync(Arg.Any<string>(), Arg.Any<GameQuery>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<Game>
            {
                Items = [new Game { Id = "g1", Slug = "quokka", Title = "Quokka" }],
                Total = 1,
            });
        _publishers.GetOwnAsync(Arg.Any<CancellationToken>()).Returns(Studio);
        _publishers.SetBioAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Studio with { Bio = call.ArgAt<string>(0) });
    }

    private static PublisherProfile Studio { get; } = new()
    {
        Id = "p1",
        DisplayName = "Studio",
        Bio = "Hello",
        AvatarUrl = "https://files.example/a.png",
        GameCount = 1,
        OtherCount = 2,
    };

    private PublisherPageViewModel Page() =>
        new(_publishers, _errors, _localization, _images,
            Substitute.For<IRuntimePlatform>(), TimeProvider.System);

    private ProfileEditorViewModel Editor() =>
        new(_publishers, _capabilities, _errors, _localization, _files, _images);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheListShowsWhoPublishesAndOpensTheirPage()
    {
        _publishers.ListAsync("stu", 1, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<PublisherProfile> { Items = [Studio], Total = 1 });
        var model = new PublishersViewModel(
            _publishers, _errors, _localization, _images, new FakeTimeProvider(DateTimeOffset.UnixEpoch))
        {
            SearchText = "stu",
        };
        string? opened = null;
        model.PublisherSelected += (_, id) => opened = id;

        await model.LoadAsync(Token);
        PublisherCardViewModel card = Assert.Single(model.Items);
        model.OpenPublisherCommand.Execute(card);

        Assert.Equal("Games: 1 · Other: 2", card.Products);
        Assert.Equal("p1", opened);
        await _images.Received(1).GetAsync(Studio.AvatarUrl, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ThePageStartsWithEverythingAndFiltersByCategory()
    {
        PublisherPageViewModel model = Page();

        await model.ShowAsync("p1", Token);

        Assert.Equal("Studio", model.DisplayName);
        Assert.Equal("Hello", model.Bio);
        Assert.Single(model.Items);
        Assert.True(model.CanFilter);
        Assert.True(model.ShowsAll);

        model.ShowCategoryCommand.Execute(CategoryFilter.Other);

        Assert.True(model.ShowsOther);
        await _publishers.Received(1).GetProductsAsync(
            "p1",
            Arg.Is<GameQuery>(query => query!.Category == CategoryFilter.Other),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task APageThatCannotBeReadSaysSoAndKeepsNothingOfThePreviousOne()
    {
        PublisherPageViewModel model = Page();
        await model.ShowAsync("p1", Token);
        _publishers.GetAsync("gone", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException(ApiErrorCode.NotFound, "no such publisher"));

        await model.ShowAsync("gone", Token);

        Assert.NotNull(model.ErrorMessage);
        Assert.False(model.IsBusy);
        Assert.Null(model.Profile);
        Assert.Empty(model.Items);
    }

    /// <summary>Two pages opened quickly: the slow first answer must not land on the second.</summary>
    [Fact]
    public async Task ASlowAnswerDoesNotReplaceThePageOpenedAfterIt()
    {
        var slow = new TaskCompletionSource<PublisherProfile>();
        _publishers.GetAsync("slow", Arg.Any<CancellationToken>()).Returns(slow.Task);
        PublisherPageViewModel model = Page();

        Task first = model.ShowAsync("slow", Token);
        await model.ShowAsync("p1", Token);
        slow.SetResult(Studio with { Id = "slow", DisplayName = "Somebody else" });
        await first;

        Assert.Equal("Studio", model.DisplayName);
    }

    // A Windows text box writes \r\n, which the server refuses as a control character.
    [Fact]
    public async Task TheDescriptionIsSavedWithTheLineEndingTheServerAccepts()
    {
        ProfileEditorViewModel model = Editor();
        await model.LoadAsync(Token);
        Assert.False(model.CanSave);

        model.Bio = " a\r\nb ";
        Assert.True(model.CanSave);
        await model.SaveCommand.ExecuteAsync(null);

        await _publishers.Received(1).SetBioAsync("a\nb", Arg.Any<CancellationToken>());
        Assert.Equal("a\nb", model.Bio);
        Assert.NotNull(model.StatusMessage);
        Assert.False(model.CanSave);
    }

    [Fact]
    public async Task ADescriptionOverTheAnnouncedLimitCannotBeSaved()
    {
        ProfileEditorViewModel model = Editor();
        await model.LoadAsync(Token);

        model.Bio = string.Concat(Enumerable.Repeat("😀", 10));
        Assert.True(model.CanSave);
        Assert.Equal("10 / 10", model.LengthText);

        model.Bio += "x";
        Assert.False(model.CanSave);
    }

    [Fact]
    public async Task APictureIsCheckedBeforeItIsSentAndDoesNotLoseTheText()
    {
        ProfileEditorViewModel model = Editor();
        await model.LoadAsync(Token);
        model.Bio = "Draft";
        _files.PickAsync(
                Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new PickedFile("a.txt", [1, 2, 3]), new PickedFile("a.png", Png));
        _publishers.SetAvatarAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(Studio);

        await model.ChooseAvatarCommand.ExecuteAsync(null);
        Assert.NotNull(model.ErrorMessage);
        await _publishers.DidNotReceive()
            .SetAvatarAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>());

        await model.ChooseAvatarCommand.ExecuteAsync(null);
        Assert.Null(model.ErrorMessage);
        await _publishers.Received(1).SetAvatarAsync(Png, Arg.Any<CancellationToken>());
        Assert.Equal("Draft", model.Bio);
    }

    [Fact]
    public async Task AProfileWithNothingPublicSaysNobodySeesIt()
    {
        _publishers.GetOwnAsync(Arg.Any<CancellationToken>())
            .Returns(Studio with { GameCount = 0, OtherCount = 0 });
        ProfileEditorViewModel model = Editor();

        await model.LoadAsync(Token);

        Assert.True(model.ShowNotPublic);
        Assert.False(model.IsPublic);
    }
}
