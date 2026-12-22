using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLauncher.Core.Api;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Models;
using GameLauncher.Core.Platform;
using GameLauncher.UI.Services;

namespace GameLauncher.UI.ViewModels;

/// <summary>
/// One publisher: picture, description, and everything they have published. Read only, for the
/// publisher too; editing is on the dashboard.
/// </summary>
public sealed partial class PublisherPageViewModel
    : PagedListViewModel<Game, StoreCardViewModel>, IAccountScopedPage
{
    private readonly IPublisherApi _publishers;
    private readonly IImageProvider _images;
    private readonly IRuntimePlatform _platform;

    /// <summary>Whose page was asked for, which is known before it has loaded.</summary>
    private string _publisherId = string.Empty;

    [ObservableProperty]
    private PublisherProfile? _profile;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAvatar))]
    private Bitmap? _avatar;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAll))]
    [NotifyPropertyChangedFor(nameof(ShowsGames))]
    [NotifyPropertyChangedFor(nameof(ShowsOther))]
    private CategoryFilter _filter = CategoryFilter.All;

    public PublisherPageViewModel(
        IPublisherApi publishers,
        IApiErrorPresenter errors,
        ILocalizationService localization,
        IImageProvider images,
        IRuntimePlatform platform,
        TimeProvider time)
        : base(errors, localization, time)
    {
        _publishers = publishers;
        _images = images;
        _platform = platform;
        localization.LanguageChanged += (_, _) => OnPropertyChanged(nameof(Products));
    }

    public event EventHandler<string>? GameSelected;

    public event EventHandler? BackRequested;

    public string DisplayName => Profile?.DisplayName ?? string.Empty;

    public string Bio => Profile?.Bio ?? string.Empty;

    public string Initial => PublisherCardViewModel.InitialOf(DisplayName);

    public bool HasAvatar => Avatar is not null;

    public string Products => Profile is { } profile
        ? PublisherCardViewModel.ProductCounts(profile, Localization)
        : string.Empty;

    /// <summary>Only with some of each: otherwise one choice is empty and the other is the page.</summary>
    public bool CanFilter => Profile is { GameCount: > 0, OtherCount: > 0 };

    public bool ShowsAll => Filter == CategoryFilter.All;

    public bool ShowsGames => Filter == CategoryFilter.Game;

    public bool ShowsOther => Filter == CategoryFilter.Other;

    public async Task ShowAsync(
        string publisherId, CancellationToken cancellationToken = default)
    {
        ResetForAccountChange();
        _publisherId = publisherId;
        IsBusy = true;

        try
        {
            PublisherProfile profile = await _publishers
                .GetAsync(publisherId, cancellationToken)
                .ConfigureAwait(true);

            // Somebody opened another page while this one was arriving.
            if (_publisherId != publisherId)
            {
                return;
            }

            Profile = profile;
        }
        catch (ApiException exception)
        {
            if (_publisherId == publisherId)
            {
                IsBusy = false;
                ErrorMessage = Errors.Describe(exception);
            }

            return;
        }

        // Side by side: neither the picture nor the products are worth waiting for the other.
        Task products = LoadAsync(cancellationToken);

        Bitmap? avatar = await _images
            .GetAsync(Profile?.AvatarUrl, cancellationToken)
            .ConfigureAwait(true);

        if (_publisherId == publisherId)
        {
            Avatar = avatar;
        }

        await products.ConfigureAwait(true);
    }

    [RelayCommand]
    private void ShowCategory(CategoryFilter filter) => Filter = filter;

    [RelayCommand]
    private void OpenGame(StoreCardViewModel? card)
    {
        if (card is { Game: { } game })
        {
            GameSelected?.Invoke(this, game.Slug.Length > 0 ? game.Slug : game.Id);
        }
    }

    [RelayCommand]
    private void Back() => BackRequested?.Invoke(this, EventArgs.Empty);

    protected override Task<PagedResult<Game>> RequestAsync(
        int page, CancellationToken cancellationToken) =>
        _publishers.GetProductsAsync(
            _publisherId,
            new GameQuery { Category = Filter, Page = page },
            cancellationToken);

    protected override StoreCardViewModel CreateCard(Game item) =>
        new(item, _platform.Platform);

    protected override Task LoadPictureAsync(
        StoreCardViewModel card, CancellationToken cancellationToken) =>
        card.LoadCoverAsync(_images, cancellationToken);

    public void ResetForAccountChange()
    {
        _publisherId = string.Empty;
        Profile = null;
        Avatar = null;
        ResetList(() => Filter = CategoryFilter.All);
    }

    partial void OnFilterChanged(CategoryFilter value) => ReloadUnlessResetting();

    partial void OnProfileChanged(PublisherProfile? value)
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(Bio));
        OnPropertyChanged(nameof(Initial));
        OnPropertyChanged(nameof(Products));
        OnPropertyChanged(nameof(CanFilter));
    }
}
