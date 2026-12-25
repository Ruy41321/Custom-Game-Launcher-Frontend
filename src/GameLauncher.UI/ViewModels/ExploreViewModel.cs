using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLauncher.Core.Api;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Models;
using GameLauncher.Core.Platform;
using GameLauncher.UI.Services;

namespace GameLauncher.UI.ViewModels;

/// <summary>One entry of the sort picker, named in the user's language.</summary>
public sealed partial class SortOption(GameSort sort, string resourceKey, ILocalizationService localization)
    : ViewModelBase
{
    public GameSort Sort { get; } = sort;

    public string Name => localization.Translate(resourceKey);

    public void RefreshName() => OnPropertyChanged(nameof(Name));

    /// <summary>What a screen reader announces.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// One result in Explore: the game, its cover, and whether the account already has it, which the
/// shell knows from the library it has loaded. What this machine has of it is not asked, because
/// that would be a disk lookup per card.
/// </summary>
public sealed partial class StoreCardViewModel(Game game, GamePlatform? platform = null)
    : GameCoverCardViewModel(game)
{
    /// <summary>Said on the card rather than after opening it.</summary>
    public bool IsElsewhere => platform is { } here && !Game.RunsOn(here);

    public bool IsOther => Game.Category == GameCategory.Other;

    [ObservableProperty]
    private bool _isInLibrary;

    /// <summary>The one of the featured games that has the banner.</summary>
    [ObservableProperty]
    private bool _isShown;

    /// <summary>The wide picture, loaded only for a featured game.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Backdrop))]
    private Bitmap? _banner;

    public Bitmap? Backdrop => Banner ?? Cover;

    protected override void OnCoverLoaded() => OnPropertyChanged(nameof(Backdrop));
}

/// <summary>
/// The store front. Paging, sorting and searching are all the server's decisions — this only
/// asks and renders, which is why an older client cannot be broken by a new sort order.
/// </summary>
public sealed partial class ExploreViewModel
    : PagedListViewModel<Game, StoreCardViewModel>, IAccountScopedPage
{
    private readonly ICatalogApi _catalog;
    private readonly ILibraryApi _library;
    private readonly IServerCapabilityProvider _capabilities;
    private readonly IImageProvider _images;
    private readonly GamePlatform _platform;

    /// <summary>One large picture and two beside it.</summary>
    private const int RecentCount = 3;

    /// <summary>More than this in front is nothing in front.</summary>
    private const int FeaturedCount = 6;

    private Func<string, bool> _owns = _ => false;

    /// <summary>Changes with every account, so an answer for the previous one is dropped.</summary>
    private int _recentRequest;

    private int _featuredRequest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRecent))]
    private StoreCardViewModel? _newest;

    /// <summary>Which of <see cref="FeaturedGames"/> the banner shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFeatured))]
    private StoreCardViewModel? _featured;

    /// <summary>
    /// An identifier typed by hand, for a game this list will never contain. An unlisted game is
    /// served to anybody holding its id or slug and appears in no listing, so without somewhere
    /// to type one there is no way at all to reach a game a publisher shared privately.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenIdentifierCommand))]
    private string _identifierText = string.Empty;

    [ObservableProperty]
    private SortOption _selectedSort;

    /// <summary>Hides what has no build for the device this launcher runs on.</summary>
    [ObservableProperty]
    private bool _onlyThisPlatform;

    /// <summary>
    /// Adds what is not a game to the results. Never remembered between runs: this page is for
    /// games, and somebody who once looked for a tool has not asked for it to stop being so.
    /// </summary>
    [ObservableProperty]
    private bool _includeOther;

    /// <summary>Whether the server has categories, and so whether the filter means anything.</summary>
    [ObservableProperty]
    private bool _canIncludeOther;

    /// <summary>Whether the author's name leads anywhere on this server.</summary>
    [ObservableProperty]
    private bool _canOpenPublishers;

    public ExploreViewModel(
        ICatalogApi catalog,
        ILibraryApi library,
        IServerCapabilityProvider capabilities,
        IApiErrorPresenter errors,
        ILocalizationService localization,
        IImageProvider images,
        IRuntimePlatform platform,
        TimeProvider time)
        : base(errors, localization, time)
    {
        _catalog = catalog;
        _library = library;
        _capabilities = capabilities;
        _images = images;
        _platform = platform.Platform;
        _onlyThisPlatform = FiltersByPlatform;
        Tags = new TagPickerViewModel(localization);
        Tags.Changed += (_, _) => ReloadUnlessResetting();

        SortOptions =
        [
            new SortOption(GameSort.Popular, "Explore.Sort.Popular", localization),
            new SortOption(GameSort.ReleaseDate, "Explore.Sort.ReleaseDate", localization),
            new SortOption(GameSort.Title, "Explore.Sort.Title", localization),
            new SortOption(GameSort.Recent, "Explore.Sort.Recent", localization),
        ];
        _selectedSort = SortOptions[0];

        localization.LanguageChanged += (_, _) =>
        {
            foreach (SortOption option in SortOptions)
            {
                option.RefreshName();
            }
        };
    }

    /// <summary>Raised when the user asks to see one game in full.</summary>
    public event EventHandler<string>? GameSelected;

    /// <summary>Raised when the user asks who published a game.</summary>
    public event EventHandler<string>? PublisherSelected;

    public ObservableCollection<StoreCardViewModel> Games => Items;

    public IReadOnlyList<SortOption> SortOptions { get; }

    /// <summary>The kinds of game to look for. Several narrow the list, they do not widen it.</summary>
    public TagPickerViewModel Tags { get; }

    /// <summary>What the operator of the server put in front, the latest first.</summary>
    public ObservableCollection<StoreCardViewModel> FeaturedGames { get; } = [];

    public bool HasManyFeatured => FeaturedGames.Count > 1;

    public bool ShowFeatured => Featured is not null && SearchText.Trim().Length == 0;

    /// <summary>What came right before <see cref="Newest"/>.</summary>
    public ObservableCollection<StoreCardViewModel> AlsoRecent { get; } = [];

    /// <summary>Not over the answer to a search, which is what somebody asked for instead.</summary>
    public bool ShowRecent => Newest is not null && SearchText.Trim().Length == 0;

    /// <summary>
    /// The band the page opens with. Asked for apart from the list, because it does not follow
    /// the list's search or order, and silent about a failure: the list below will say it.
    /// </summary>
    public async Task LoadRecentAsync(CancellationToken cancellationToken = default)
    {
        int request = ++_recentRequest;

        PagedResult<Game> result;
        try
        {
            result = await _catalog
                .ExploreAsync(
                    new GameQuery
                    {
                        Sort = GameSort.Recent,
                        Platform = FiltersByPlatform ? _platform : null,
                        PageSize = RecentCount,
                    },
                    cancellationToken)
                .ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is ApiException or OperationCanceledException)
        {
            return;
        }

        if (request != _recentRequest)
        {
            return;
        }

        List<StoreCardViewModel> cards = [.. result.Items.Take(RecentCount).Select(CreateCard)];
        Newest = cards.FirstOrDefault();
        AlsoRecent.Clear();
        foreach (StoreCardViewModel card in cards.Skip(1))
        {
            AlsoRecent.Add(card);
        }

        foreach (StoreCardViewModel card in cards)
        {
            await card.LoadCoverAsync(_images, cancellationToken).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// The games in front. Not narrowed to the device: being always there is what featuring is for.
    /// Silent about a failure, as the band below is.
    /// </summary>
    public async Task LoadFeaturedAsync(CancellationToken cancellationToken = default)
    {
        int request = ++_featuredRequest;
        List<StoreCardViewModel> cards = [];
        try
        {
            ServerCapabilities server = await _capabilities
                .GetAsync(cancellationToken)
                .ConfigureAwait(true);

            if (server.Catalog.Featured)
            {
                PagedResult<Game> result = await _catalog
                    .ExploreAsync(
                        new GameQuery
                        {
                            OnlyFeatured = true,
                            Category = CategoryFilter.All,
                            PageSize = FeaturedCount,
                        },
                        cancellationToken)
                    .ConfigureAwait(true);
                cards = [.. result.Items.Take(FeaturedCount).Select(CreateCard)];
            }
        }
        catch (Exception exception) when (exception is ApiException or OperationCanceledException)
        {
            return;
        }

        if (request != _featuredRequest)
        {
            return;
        }

        string? shown = Featured?.Game.Id;
        FeaturedGames.Clear();
        foreach (StoreCardViewModel card in cards)
        {
            FeaturedGames.Add(card);
        }

        OnPropertyChanged(nameof(HasManyFeatured));
        Featured = cards.FirstOrDefault(card => card.Game.Id == shown) ?? cards.FirstOrDefault();

        foreach (StoreCardViewModel card in cards)
        {
            await card.LoadCoverAsync(_images, cancellationToken).ConfigureAwait(true);
        }

        foreach (StoreCardViewModel card in cards)
        {
            await LoadBannerAsync(card, cancellationToken).ConfigureAwait(true);
        }
    }

    /// <summary>A cover is small for a banner, and the wide picture is only in the game's detail.</summary>
    private async Task LoadBannerAsync(
        StoreCardViewModel card, CancellationToken cancellationToken)
    {
        try
        {
            GameDetail detail = await _catalog
                .GetGameAsync(card.Game.Id, cancellationToken)
                .ConfigureAwait(true);

            if (detail.Artwork(MediaKind.Banner) is { } banner)
            {
                card.Banner = await _images
                    .GetAsync(banner.Url, cancellationToken)
                    .ConfigureAwait(true);
            }
        }
        catch (Exception exception) when (exception is ApiException or OperationCanceledException)
        {
            // The cover stays.
        }
    }

    [RelayCommand]
    private void ShowFeaturedGame(StoreCardViewModel? card)
    {
        if (card is not null)
        {
            Featured = card;
        }
    }

    partial void OnFeaturedChanged(StoreCardViewModel? value)
    {
        foreach (StoreCardViewModel card in FeaturedGames)
        {
            card.IsShown = card == value;
        }
    }

    /// <summary>Told by the shell, which has the library: which games the account already has.</summary>
    public void MarkOwned(Func<string, bool> owns)
    {
        _owns = owns;
        StoreCardViewModel[] first = Newest is { } newest ? [newest] : [];
        foreach (StoreCardViewModel card in Items.Concat(AlsoRecent).Concat(FeaturedGames).Concat(first))
        {
            card.IsInLibrary = owns(card.Game.Id);
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(SearchText))
        {
            OnPropertyChanged(nameof(ShowRecent));
            OnPropertyChanged(nameof(ShowFeatured));
        }
    }

    [RelayCommand]
    private void OpenGame(StoreCardViewModel? card)
    {
        if (card is { Game: { } game })
        {
            GameSelected?.Invoke(this, game.Slug.Length > 0 ? game.Slug : game.Id);
        }
    }

    /// <summary>
    /// Opens whatever was typed, without asking the server first whether it exists. The detail
    /// page has to describe a refusal anyway — it is reached from three other places — and a
    /// lookup here would only mean the same 404 arriving twice, in two wordings.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpenIdentifier))]
    private void OpenIdentifier() => GameSelected?.Invoke(this, IdentifierText.Trim());

    private bool CanOpenIdentifier() => IdentifierText.Trim().Length > 0;

    [RelayCommand]
    private async Task AddToLibraryAsync(
        StoreCardViewModel? card, CancellationToken cancellationToken)
    {
        if (card is not { Game: { } game })
        {
            return;
        }

        try
        {
            await _library.AddAsync(game.Id, cancellationToken).ConfigureAwait(true);
            card.IsInLibrary = true;
        }
        catch (ApiException exception)
        {
            ErrorMessage = Errors.Describe(exception);
        }
    }

    [RelayCommand]
    private void OpenPublisher(StoreCardViewModel? card)
    {
        if (card is not null)
        {
            PublisherSelected?.Invoke(this, card.Game.Publisher.Id);
        }
    }

    /// <summary>
    /// A phone starts from what it can install. Most of a catalog is for PCs, and a list of games
    /// that end in "not for this phone" is not worth opening on.
    /// </summary>
    private bool FiltersByPlatform => _platform == GamePlatform.Android;

    protected override async Task<PagedResult<Game>> RequestAsync(
        int page, CancellationToken cancellationToken)
    {
        PagedResult<Game> result = await _catalog
            .ExploreAsync(
                new GameQuery
                {
                    Search = SearchText,
                    Sort = SelectedSort.Sort,
                    Category = IncludeOther ? CategoryFilter.All : CategoryFilter.Unspecified,
                    Platform = OnlyThisPlatform ? _platform : null,
                    Tags = Tags.Selected,
                    Page = page,
                },
                cancellationToken)
            .ConfigureAwait(true);

        ServerCapabilities server = await _capabilities
            .GetAsync(cancellationToken)
            .ConfigureAwait(true);

        Tags.Offer(server.Catalog.Tags, server.Catalog.MaxTagsPerGame);
        CanIncludeOther = server.Catalog.SupportsOther;
        CanOpenPublishers = server.Publishers.Supported;
        return result;
    }

    protected override StoreCardViewModel CreateCard(Game item) =>
        new(item, _platform) { IsInLibrary = _owns(item.Id) };

    protected override Task LoadPictureAsync(
        StoreCardViewModel card, CancellationToken cancellationToken) =>
        card.LoadCoverAsync(_images, cancellationToken);

    partial void OnSelectedSortChanged(SortOption value) => ReloadUnlessResetting();

    partial void OnOnlyThisPlatformChanged(bool value) => ReloadUnlessResetting();

    partial void OnIncludeOtherChanged(bool value) => ReloadUnlessResetting();

    /// <summary>
    /// Everything here came from a search made with the previous account's token, including the
    /// search itself: what somebody typed is as much theirs as the results it found.
    /// </summary>
    public void ResetForAccountChange()
    {
        IdentifierText = string.Empty;
        _recentRequest++;
        _featuredRequest++;
        _owns = _ => false;
        Newest = null;
        AlsoRecent.Clear();
        Featured = null;
        FeaturedGames.Clear();
        OnPropertyChanged(nameof(HasManyFeatured));
        ResetList(() =>
        {
            SelectedSort = SortOptions[0];
            IncludeOther = false;
            Tags.Clear();
            OnlyThisPlatform = FiltersByPlatform;
        });
    }
}
