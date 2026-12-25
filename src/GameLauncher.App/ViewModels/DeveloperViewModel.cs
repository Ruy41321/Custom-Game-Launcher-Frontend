using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLauncher.App.Services;
using GameLauncher.Core.Android;
using GameLauncher.Core.Api;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Models;
using GameLauncher.Core.Platform;
using GameLauncher.Core.Publishing;
using GameLauncher.UI.Services;
using GameLauncher.UI.ViewModels;

namespace GameLauncher.App.ViewModels;

/// <summary>
/// The publisher's page: their own games including drafts, the versions and builds of the
/// selected one, the flow that turns a directory into a build people can install, and — through
/// three child view models — the game's own fields, its artwork and its devlog.
///
/// The children are children rather than pages of their own because a publisher works on **one
/// game at a time**: the selected game is the context all four share, and separate pages would
/// mean selecting it three times or inventing a shared navigation state that D17 does not have.
/// Tabs over child view models are binding, not navigation, so the one-way rule stays intact —
/// and three smaller view models give three readable test classes instead of one enormous one.
///
/// Every rule this page appears to enforce is enforced again server-side. What it does here is
/// avoid offering an action that would be refused (D8).
/// </summary>
public sealed partial class DeveloperViewModel : PublisherDashboard
{
    private readonly ICatalogApi _catalog;
    private readonly IPublishingApi _publishing;
    private readonly IBuildPublisher _publisher;
    private readonly IApiErrorPresenter _errors;
    private readonly ILocalizationService _localization;
    private readonly IRuntimePlatform _platform;
    private readonly IFolderPicker _folders;
    private readonly IFilePicker _files;
    private readonly IApkInspector _apks;
    private readonly IServerCapabilityProvider _capabilities;
    private readonly IImageProvider _images;

    private CancellationTokenSource? _publishCancellation;

    /// <summary>See <see cref="OnGameUpdated"/>: a saved edit is not a change of selection.</summary>
    private bool _suppressSelectionReload;

    [ObservableProperty]
    private PendingDeletion? _pendingDeletion;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private Game? _selectedGame;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGame))]
    [NotifyPropertyChangedFor(nameof(ShowSelectGame))]
    [NotifyPropertyChangedFor(nameof(IsDraftProduct))]
    private GameDetail? _selected;

    [ObservableProperty]
    private VersionRowViewModel? _selectedVersion;

    [ObservableProperty]
    private PublishProgress? _progress;

    // --- the new-game form ---------------------------------------------------------------

    [ObservableProperty]
    private string _newGameTitle = string.Empty;

    [ObservableProperty]
    private string _newGameSummary = string.Empty;

    // --- the new-version form ------------------------------------------------------------

    [ObservableProperty]
    private string _newVersionSemver = string.Empty;

    [ObservableProperty]
    private BuildStage _newVersionStage = BuildStage.Beta;

    [ObservableProperty]
    private string _newVersionNotes = string.Empty;

    /// <summary>Whether a version still hidden comes out once its build is on the server.</summary>
    [ObservableProperty]
    private bool _publishWhenReady = true;

    /// <summary>The number last put in the box by the page, so a typed one is never replaced.</summary>
    private string _suggestedSemver = string.Empty;

    // --- the publish form ----------------------------------------------------------------

    [ObservableProperty]
    private string _buildName = string.Empty;

    [ObservableProperty]
    private string _buildDirectory = string.Empty;

    [ObservableProperty]
    private string _entrypoint = string.Empty;

    [ObservableProperty]
    private string _launchArgs = string.Empty;

    [ObservableProperty]
    private string _apkPath = string.Empty;

    /// <summary>What the chosen package says about itself. Null until one has been read.</summary>
    [ObservableProperty]
    private ApkInfo? _apk;

    public DeveloperViewModel(
        ICatalogApi catalog,
        IPublishingApi publishing,
        IBuildPublisher publisher,
        IApiErrorPresenter errors,
        ILocalizationService localization,
        IRuntimePlatform platform,
        IFolderPicker folders,
        IFilePicker files,
        IApkInspector apks,
        IServerCapabilityProvider capabilities,
        GameEditorViewModel editor,
        GameMediaViewModel artwork,
        GameDevlogViewModel devlog,
        ProfileEditorViewModel profile,
        DeveloperTokensViewModel tokens,
        IImageProvider images)
    {
        _images = images;
        _catalog = catalog;
        _publishing = publishing;
        _publisher = publisher;
        _errors = errors;
        _localization = localization;
        _platform = platform;
        _folders = folders;
        _files = files;
        _apks = apks;
        _capabilities = capabilities;
        NewGameTags = new TagPickerViewModel(localization);

        Editor = editor;
        Artwork = artwork;
        Devlog = devlog;
        Profile = profile;
        Tokens = tokens;

        // The editor is the one child that can change what the list above shows, so the list
        // hears about a save rather than being reloaded wholesale for a title edit.
        Editor.GameUpdated += OnGameUpdated;
        Artwork.ArtworkChanged += OnArtworkChanged;

        BuildPlatform = platform.Platform;
        Architecture = platform.Architecture;

        Games.CollectionChanged += OnGamesChanged;
    }

    /// <summary>
    /// Raised when the publisher asks to see the selected game the way a player sees it. The
    /// shell listens, exactly as it listens to Explore and the library (D17) — this page does
    /// not know the game page exists.
    /// </summary>
    public override event EventHandler<string>? GameSelected;

    public override event EventHandler<string>? PublicPageRequested
    {
        add => Profile.PublicPageRequested += value;
        remove => Profile.PublicPageRequested -= value;
    }

    public override event EventHandler<Bitmap?>? OwnAvatarChanged
    {
        add => Profile.AvatarChanged += value;
        remove => Profile.AvatarChanged -= value;
    }

    /// <summary>What kind of game the new one is.</summary>
    public TagPickerViewModel NewGameTags { get; }

    /// <summary>The selected game's own fields — title, summary, release date, visibility.</summary>
    public GameEditorViewModel Editor { get; }

    public GameMediaViewModel Artwork { get; }

    public GameDevlogViewModel Devlog { get; }

    public ProfileEditorViewModel Profile { get; }

    public DeveloperTokensViewModel Tokens { get; }

    /// <summary>The tokens take the page's place, as the profile does.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGame))]
    [NotifyPropertyChangedFor(nameof(ShowSelectGame))]
    private bool _isTokensOpen;

    /// <summary>Whether the server has developer tokens.</summary>
    [ObservableProperty]
    private bool _canManageTokens;

    /// <summary>Whether the server can put a build in the place of another.</summary>
    [ObservableProperty]
    private bool _canReplaceBuilds;

    /// <summary>Asked for each time: it is never what the form starts from.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPublish))]
    [NotifyPropertyChangedFor(nameof(IsReplacing))]
    [NotifyPropertyChangedFor(nameof(IsAdding))]
    private bool _replaceBuild;

    public bool CanReplaceHere => CanReplaceBuilds && IsPlatformTaken;

    public bool MustChooseElsewhere => !CanReplaceBuilds && IsPlatformTaken;

    public bool IsReplacing => CanReplaceHere && ReplaceBuild;

    /// <summary>What the button says when it neither makes a version nor replaces a build.</summary>
    public bool IsAdding => !IsNewVersion && !IsReplacing;

    /// <summary>The profile takes the place of the selected game, which stays selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGame))]
    [NotifyPropertyChangedFor(nameof(ShowSelectGame))]
    private bool _isProfileOpen;

    /// <summary>Whether the server has publisher pages.</summary>
    [ObservableProperty]
    private bool _canEditProfile;

    /// <summary>Whether the server tells a game from anything else.</summary>
    [ObservableProperty]
    private bool _canChooseCategory;

    [ObservableProperty]
    private bool _newGameIsOther;

    /// <summary>The form for a new product takes the page's place, as the profile does.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGame))]
    [NotifyPropertyChangedFor(nameof(ShowSelectGame))]
    private bool _isCreatingGame;

    /// <summary>
    /// Whether the build makes a version of its own or joins <see cref="SelectedVersion"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VersionTargetIndex))]
    private bool _isNewVersion = true;

    /// <summary><see cref="IsNewVersion"/> for the two segments of the form.</summary>
    public int VersionTargetIndex
    {
        get => IsNewVersion ? 0 : 1;
        set => IsNewVersion = value != 1;
    }

    public bool HasVersions => Versions.Count > 0;

    /// <summary>A published version of a product nobody can see is the likeliest surprise here.</summary>
    public bool IsDraftProduct => Selected is { Game.Visibility: GameVisibility.Draft };

    [ObservableProperty]
    private bool _isShowingMoreOptions;

    [RelayCommand]
    private void ToggleMoreOptions() => IsShowingMoreOptions = !IsShowingMoreOptions;

    public string TargetSemver =>
        IsNewVersion ? NewVersionSemver.Trim() : SelectedVersion?.Semver ?? string.Empty;

    /// <summary>The number typed for a new version belongs to one that is already there.</summary>
    public bool IsVersionTaken => IsNewVersion && VersionNumbered(NewVersionSemver) is not null;

    /// <summary>A version holds one build for each platform and architecture.</summary>
    public bool IsPlatformTaken =>
        BuildsInTheWay.Any(build => build.Status != BuildStatus.Uploading);

    /// <summary>A version that is already out is not offered the choice of coming out.</summary>
    public bool CanChooseWhenVisible => IsNewVersion || SelectedVersion is { Published: false };

    private BuildArchitecture TargetArchitecture =>
        IsAndroidBuild ? BuildArchitecture.Arm64 : Architecture;

    /// <summary>One, or two while a replacement is not finished.</summary>
    private IEnumerable<GameBuild> BuildsInTheWay => IsNewVersion || SelectedVersion is not { } version
        ? []
        : version.Builds.Where(build =>
            build.Platform == BuildPlatform && build.Architecture == TargetArchitecture);

    public bool ShowGame => Selected is not null && !HasSomethingElseOpen;

    public bool ShowSelectGame => Selected is null && !HasSomethingElseOpen;

    private bool HasSomethingElseOpen => IsProfileOpen || IsTokensOpen || IsCreatingGame;

    public ObservableCollection<Game> Games { get; } = [];

    /// <summary>The same games with their covers, for the list beside the page.</summary>
    public ObservableCollection<ProductCardViewModel> Products { get; } = [];

    /// <summary>The selected one, for the picture across the top of the page.</summary>
    public ProductCardViewModel? SelectedProduct => Products.FirstOrDefault(
        product => string.Equals(product.Game.Id, SelectedGame?.Id, StringComparison.Ordinal));

    public ObservableCollection<VersionRowViewModel> Versions { get; } = [];

    public ObservableCollection<GameBuild> Builds { get; } = [];

    public IReadOnlyList<GameVisibility> Visibilities { get; } = Enum.GetValues<GameVisibility>();

    public IReadOnlyList<BuildStage> Stages { get; } = Enum.GetValues<BuildStage>();

    /// <summary>
    /// Android joins the list once the server has said it accepts it (D83): an older one would
    /// refuse the build after the version had been created.
    /// </summary>
    public ObservableCollection<GamePlatform> Platforms { get; } =
        [GamePlatform.Windows, GamePlatform.Linux, GamePlatform.MacOs];

    public IReadOnlyList<BuildArchitecture> Architectures { get; } =
        Enum.GetValues<BuildArchitecture>();

    /// <summary>
    /// Defaults to the machine doing the publishing, which is what it is nearly always
    /// building for — and being wrong here produces a build nobody can install.
    /// </summary>
    [ObservableProperty]
    private GamePlatform _buildPlatform;

    [ObservableProperty]
    private BuildArchitecture _architecture;

    [ObservableProperty]
    private GameVisibility _newGameVisibility = GameVisibility.Draft;

    public bool IsPublishing => Progress is not null;

    public bool HasPendingDeletion => PendingDeletion is not null;

    public bool CanCreateGame => !IsBusy && !IsPublishing && NewGameTitle.Trim().Length > 0;

    public bool CanPublish =>
        !IsPublishing
        && !IsBusy
        && TargetSemver.Length > 0
        && !IsVersionTaken
        && (!IsPlatformTaken || IsReplacing)
        && (IsAndroidBuild
            ? Apk is not null
            : BuildDirectory.Trim().Length > 0 && Entrypoint.Trim().Length > 0);

    /// <summary>An Android build is one file, so the form asks for that and nothing else.</summary>
    public bool IsAndroidBuild => BuildPlatform == GamePlatform.Android;

    public string ApkSummary => Apk is { } apk
        ? _localization.Translate(
            "Publish.ApkSummary",
            apk.Package.PackageName,
            apk.VersionName,
            apk.Package.VersionCode.ToString(CultureInfo.CurrentCulture),
            AndroidVersions.NameOf(apk.Package.MinSdk))
        : string.Empty;

    public bool ShowApkDebugKeyWarning => IsAndroidBuild && Apk is { SignedWithDebugKey: true };

    /// <summary>
    /// Available for a draft too, which is the case worth stating: the server serves a game's
    /// detail to whoever may edit it whatever its visibility, so a publisher can read their own
    /// unreleased page. Nothing else on this launcher can.
    /// </summary>
    public bool CanOpenGamePage => SelectedGame is not null;

    public string PublishPhaseText => Progress is { } report
        ? _localization.Translate("Publish." + report.Phase)
        : string.Empty;

    public double PublishFraction => Progress?.Fraction ?? 0;

    public bool IsPublishProgressIndeterminate => Progress?.Phase
        is PublishPhase.Packaging or PublishPhase.Negotiating or PublishPhase.Finalizing;

    public string PublishDetail => Progress is { Phase: PublishPhase.Uploading } report
        ? _localization.Translate(
            "Download.Progress",
            ByteSize.Format(report.UploadedBytes, CultureInfo.CurrentCulture),
            ByteSize.Format(report.TotalBytes, CultureInfo.CurrentCulture))
        : Progress is { Phase: PublishPhase.Packaging } packaging && packaging.TotalFiles > 0
            ? _localization.Translate(
                "Download.Progress",
                packaging.FilesHashed.ToString(CultureInfo.CurrentCulture),
                packaging.TotalFiles.ToString(CultureInfo.CurrentCulture))
            : string.Empty;

    [RelayCommand]
    public override async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        ErrorMessage = null;

        try
        {
            PagedResult<Game> mine = await _catalog
                .GetMyGamesAsync(
                    new GameQuery { Sort = GameSort.Recent, PageSize = GameQuery.MaxPageSize },
                    cancellationToken)
                .ConfigureAwait(true);

            Games.Clear();
            foreach (Game game in mine.Items)
            {
                Games.Add(game);
            }

            ServerCapabilities server = await _capabilities
                .GetAsync(cancellationToken)
                .ConfigureAwait(true);

            CanEditProfile = server.Publishers.Supported;
            CanManageTokens = server.DeveloperTokens.Supported;
            CanReplaceBuilds = server.Builds.Replace;
            CanChooseCategory = server.Catalog.SupportsOther;
            Editor.CanChooseCategory = CanChooseCategory;
            NewGameTags.Offer(server.Catalog.Tags, server.Catalog.MaxTagsPerGame);
            Editor.Tags.Offer(server.Catalog.Tags, server.Catalog.MaxTagsPerGame);

            if (server.Builds.Accepts(GamePlatform.Android)
                && !Platforms.Contains(GamePlatform.Android))
            {
                Platforms.Add(GamePlatform.Android);
            }
        }
        catch (ApiException exception)
        {
            ErrorMessage = _errors.Describe(exception);
        }
        finally
        {
            IsBusy = false;
            RaiseDerived();
        }
    }

    /// <summary>Follows <see cref="Games"/>, keeping the cards whose game has not changed.</summary>
    private void OnGamesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Dictionary<string, ProductCardViewModel> before = Products
            .DistinctBy(product => product.Game.Id)
            .ToDictionary(product => product.Game.Id, StringComparer.Ordinal);

        Products.Clear();
        foreach (Game game in Games)
        {
            bool known = before.TryGetValue(game.Id, out ProductCardViewModel? product)
                && product.Game == game;
            if (!known)
            {
                product = new ProductCardViewModel(game);
                _ = product.LoadCoverAsync(_images);
            }

            Products.Add(product!);
        }

        MarkSelectedProduct();
    }

    private void MarkSelectedProduct()
    {
        foreach (ProductCardViewModel product in Products)
        {
            product.IsSelected = string.Equals(
                product.Game.Id, SelectedGame?.Id, StringComparison.Ordinal);
        }

        OnPropertyChanged(nameof(SelectedProduct));
    }

    /// <summary>Also the way back from the profile and the new product to the one selected.</summary>
    [RelayCommand]
    private void SelectProduct(ProductCardViewModel? product)
    {
        if (product is null)
        {
            return;
        }

        CloseOthers();
        SelectedGame = Games.FirstOrDefault(game => game.Id == product.Game.Id);
    }

    [RelayCommand]
    private void StartGame()
    {
        CloseOthers();
        IsCreatingGame = true;
    }

    [RelayCommand]
    private void AbandonGame() => IsCreatingGame = false;

    /// <summary>Points the form at a version of the list: another platform, or its first build.</summary>
    [RelayCommand]
    private void AddBuildTo(VersionRowViewModel row)
    {
        SelectedVersion = row;
        IsNewVersion = false;
    }

    /// <summary>Points the form at one build of the list, to upload another in its place.</summary>
    [RelayCommand]
    private void StartReplacing(GameBuild build)
    {
        if (VersionRowFor(build.VersionId) is not { } row)
        {
            return;
        }

        AddBuildTo(row);
        BuildPlatform = build.Platform;
        Architecture = build.Architecture;
        ReplaceBuild = true;
    }

    private void CloseOthers()
    {
        IsProfileOpen = false;
        IsTokensOpen = false;
        IsCreatingGame = false;
        // Nobody left it on screen to find it there later.
        Tokens.ForgetSecretCommand.Execute(null);
    }

    [RelayCommand]
    private async Task OpenTokensAsync(CancellationToken cancellationToken)
    {
        CloseOthers();
        IsTokensOpen = true;
        await Tokens.LoadAsync(Games, SelectedGame, cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task OpenProfileAsync(CancellationToken cancellationToken)
    {
        CloseOthers();
        IsProfileOpen = true;
        await Profile.LoadAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private void CloseProfile() => IsProfileOpen = false;

    [RelayCommand]
    private async Task CreateGameAsync(CancellationToken cancellationToken)
    {
        ErrorMessage = null;
        StatusMessage = null;

        try
        {
            Game created = await _publishing.CreateGameAsync(
                new CreateGameRequest
                {
                    Title = NewGameTitle.Trim(),
                    Summary = NewGameSummary.Trim(),
                    Visibility = NewGameVisibility,
                    Category = CanChooseCategory
                        ? NewGameIsOther ? GameCategory.Other : GameCategory.Game
                        : null,
                    Tags = NewGameTags.HasSelected ? NewGameTags.Selected : null,
                },
                cancellationToken).ConfigureAwait(true);

            Games.Insert(0, created);
            SelectedGame = created;
            NewGameTitle = string.Empty;
            NewGameSummary = string.Empty;
            NewGameIsOther = false;
            NewGameTags.Clear();
            StatusMessage = _localization.Translate("Publish.GameCreated", created.Slug);
        }
        catch (ApiException exception)
        {
            ErrorMessage = _errors.Describe(exception);
        }
        finally
        {
            RaiseDerived();
        }
    }

    [RelayCommand]
    private async Task ChooseDirectoryAsync()
    {
        string? chosen = await _folders
            .PickAsync(_localization.Translate("Publish.ChooseDirectory"))
            .ConfigureAwait(true);

        if (chosen is null)
        {
            return;
        }

        BuildDirectory = chosen;

        // A build almost always has one obvious executable, and typing its name again is a
        // chance to get it wrong in a way that only shows up after the upload. One that is not in
        // this directory was left by the directory before it.
        if (Entrypoint.Length == 0 || !File.Exists(Path.Combine(chosen, Entrypoint)))
        {
            Entrypoint = GuessEntrypoint(chosen) ?? string.Empty;
        }

        RaiseDerived();
    }

    [RelayCommand]
    private async Task ChooseApkAsync()
    {
        string? chosen = await _files
            .PickPathAsync(_localization.Translate("Publish.ChooseApk"), ["apk"])
            .ConfigureAwait(true);

        if (chosen is null)
        {
            return;
        }

        ErrorMessage = null;
        StatusMessage = null;
        Apk = null;
        ApkPath = chosen;

        try
        {
            Apk = await _apks.InspectAsync(chosen).ConfigureAwait(true);
            FollowApkVersion(Apk.VersionName);
        }
        catch (ApkException exception)
        {
            ErrorMessage = Describe(exception);
        }

        RaiseDerived();
    }

    /// <summary>
    /// One press does the three steps a release is made of: the version if it is a new one, the
    /// build, and then making it visible. In that order, so that players never see a version
    /// with nothing in it, and an upload that fails leaves a draft to try again on.
    /// </summary>
    [RelayCommand]
    private async Task PublishAsync()
    {
        if (Selected is null || !CanPublish)
        {
            return;
        }

        string gameId = Selected.Game.Id;
        bool replacing = IsReplacing;
        // An unfinished replacement is found again by the server.
        string? unfinishedBuildId = replacing
            ? null
            : BuildsInTheWay.FirstOrDefault(build => build.Status == BuildStatus.Uploading)?.Id;
        ErrorMessage = null;
        StatusMessage = null;
        Progress = new PublishProgress { Phase = PublishPhase.Packaging };

        using CancellationTokenSource cancellation = new();
        _publishCancellation = cancellation;

        try
        {
            VersionRowViewModel version = IsNewVersion
                ? await CreateVersionAsync(gameId, cancellation.Token).ConfigureAwait(true)
                : SelectedVersion!;

            PublishResult result = await _publisher.PublishAsync(
                new PublishRequest
                {
                    GameIdOrSlug = gameId,
                    VersionId = version.Id,
                    UnfinishedBuildId = unfinishedBuildId,
                    Replace = replacing,
                    Platform = BuildPlatform,
                    Architecture = TargetArchitecture,
                    Name = BuildName.Trim(),
                    Directory = IsAndroidBuild
                        ? Path.GetDirectoryName(ApkPath) ?? string.Empty
                        : BuildDirectory.Trim(),
                    Entrypoint = IsAndroidBuild ? Path.GetFileName(ApkPath) : Entrypoint.Trim(),
                    LaunchArgs = IsAndroidBuild ? string.Empty : LaunchArgs.Trim(),
                },
                new Progress<PublishProgress>(report =>
                {
                    if (IsPublishing)
                    {
                        Progress = report;
                    }
                }),
                cancellation.Token).ConfigureAwait(true);

            // Ready for the next release. The files go too, so that a second press cannot send
            // the same ones again under the next number.
            BuildName = string.Empty;
            BuildDirectory = string.Empty;
            Entrypoint = string.Empty;
            ApkPath = string.Empty;
            Apk = null;

            if (IsShowing(gameId))
            {
                // The unfinished one this has completed, and the one whose place it has taken.
                foreach (GameBuild gone in BuildsOf(version.Id).Where(build =>
                    build.Id == result.Build.Id
                    || (build.Platform == result.Build.Platform
                        && build.Architecture == result.Build.Architecture)))
                {
                    Builds.Remove(gone);
                }

                Builds.Insert(0, result.Build);
                version.Builds = BuildsOf(version.Id);
                IsNewVersion = true;
            }

            string uploaded = _localization.Translate(
                "Publish.BuildReady",
                ByteSize.Format(result.UploadedBytes, CultureInfo.CurrentCulture),
                result.BlobsAlreadyPresent.ToString(CultureInfo.CurrentCulture));

            if (!version.Published && PublishWhenReady)
            {
                version.Version = await _publishing.UpdateVersionAsync(
                    gameId,
                    version.Id,
                    new VersionChanges { Published = true },
                    cancellation.Token).ConfigureAwait(true);
            }

            StatusMessage = _localization.Translate(
                version.Published ? "Publish.VersionPublished" : "Publish.VersionIsDraft",
                version.Semver) + " " + uploaded;
        }
        catch (Exception exception) when (
            exception is ApiException or PublishingException or ApkException
                or OperationCanceledException)
        {
            ErrorMessage = Describe(exception);
            await FindUnfinishedBuildAsync(gameId).ConfigureAwait(true);
        }
        finally
        {
            _publishCancellation = null;
            Progress = null;
            RaiseDerived();
        }
    }

    /// <summary>
    /// Creates the version hidden and points the form at it, so that a second attempt does not
    /// make a second version.
    /// </summary>
    private async Task<VersionRowViewModel> CreateVersionAsync(
        string gameId, CancellationToken cancellationToken)
    {
        GameVersion created = await _publishing.CreateVersionAsync(
            gameId,
            new CreateVersionRequest
            {
                Semver = NewVersionSemver.Trim(),
                Stage = NewVersionStage,
                ReleaseNotes = NewVersionNotes.Trim(),
                Publish = false,
            },
            cancellationToken).ConfigureAwait(true);

        VersionRowViewModel row = new(created, []);
        NewVersionNotes = string.Empty;

        if (IsShowing(gameId))
        {
            Versions.Insert(0, row);
            SelectedVersion = row;
            IsNewVersion = false;
            SuggestVersion();
        }

        return row;
    }

    /// <summary>
    /// An upload that stopped halfway has left its build on the server, and creating it again
    /// would be refused. Finding it is what lets the next attempt go on from there.
    /// </summary>
    private async Task FindUnfinishedBuildAsync(string gameId)
    {
        try
        {
            GameDetail detail = await _catalog.GetGameAsync(gameId).ConfigureAwait(true);
            if (!IsShowing(gameId))
            {
                return;
            }

            Builds.Clear();
            foreach (GameBuild build in detail.Builds)
            {
                Builds.Add(build);
            }

            foreach (VersionRowViewModel row in Versions)
            {
                row.Builds = BuildsOf(row.Id);
            }
        }
        catch (ApiException)
        {
            // The failure already on screen is the one worth reading.
        }
    }

    private bool IsShowing(string gameId) =>
        string.Equals(Selected?.Game.Id, gameId, StringComparison.Ordinal);

    private VersionRowViewModel? VersionNumbered(string semver) => Versions.FirstOrDefault(
        row => string.Equals(row.Semver, semver.Trim(), StringComparison.Ordinal));

    /// <summary>
    /// Puts the number after the newest one in the box, unless somebody has typed their own.
    /// </summary>
    private void SuggestVersion()
    {
        if (NewVersionSemver != _suggestedSemver && VersionNumbered(NewVersionSemver) is null)
        {
            return;
        }

        string next = "0.1.0";
        if (Versions.FirstOrDefault() is { } newest)
        {
            next = newest.Semver;
            do
            {
                string[] parts = next.Split('.');
                if (!int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int last)
                    || last == int.MaxValue)
                {
                    next = string.Empty;
                    break;
                }

                parts[^1] = (last + 1).ToString(CultureInfo.InvariantCulture);
                next = string.Join('.', parts);
            }
            while (VersionNumbered(next) is not null);

            NewVersionStage = newest.Stage;
        }

        _suggestedSemver = next;
        NewVersionSemver = next;
    }

    /// <summary>
    /// A package says which version it is, so the form follows it: the version with that number
    /// if there is one, a new one if not.
    /// </summary>
    private void FollowApkVersion(string versionName)
    {
        if (VersionNumbered(versionName) is { } existing)
        {
            AddBuildTo(existing);
        }
        else if (IsNewVersion && NewVersionSemver == _suggestedSemver && SemverShape().IsMatch(versionName))
        {
            _suggestedSemver = versionName;
            NewVersionSemver = versionName;
        }
    }

    [GeneratedRegex(@"^[0-9]+(\.[0-9]+){0,2}\z")]
    private static partial Regex SemverShape();

    [RelayCommand]
    private void CancelPublish() => _publishCancellation?.Cancel();

    /// <summary>
    /// Opens the selected game's own page — the one a player lands on — so that a publisher can
    /// see what they have made rather than inferring it from the boxes they filled in. The
    /// dashboard shows fields and lists; whether the banner is the right way round, whether the
    /// summary reads as a sentence and whether the screenshots are in a sensible order are all
    /// questions only that page answers.
    ///
    /// The slug is preferred over the id because it is what a URL and a support message would
    /// carry, and the id is the fallback for a game whose slug the server has not derived yet.
    /// </summary>
    [RelayCommand]
    private void OpenGamePage()
    {
        if (SelectedGame is not { } game)
        {
            return;
        }

        GameSelected?.Invoke(this, game.Slug.Length > 0 ? game.Slug : game.Id);
    }

    /// <summary>
    /// Publishes a version that was created without "publish it now", or withdraws one that was.
    ///
    /// This is a command and not a checkbox because it is a request to the server that can be
    /// refused, and a checkbox that silently springs back is worse than a button that reports
    /// why. Publishing is safe to press twice — the server keeps the original date — and
    /// withdrawing is offered because it is the reversible thing standing next to Delete: a
    /// version published by mistake can be taken back out of sight without taking its builds,
    /// its uploads and its devlog links with it.
    ///
    /// No confirmation prompt (D43 is about deletions): both directions are undone by pressing
    /// the other button, and nothing is destroyed either way.
    /// </summary>
    [RelayCommand]
    private async Task SetVersionPublishedAsync(VersionRowViewModel row)
    {
        if (Selected is null)
        {
            return;
        }

        ErrorMessage = null;
        StatusMessage = null;
        IsBusy = true;
        RaiseDerived();

        bool publishing = !row.Published;

        try
        {
            GameVersion updated = await _publishing.UpdateVersionAsync(
                Selected.Game.Id,
                row.Id,
                new VersionChanges { Published = publishing }).ConfigureAwait(true);

            row.Version = updated;
            StatusMessage = _localization.Translate(
                publishing ? "Publish.VersionPublished" : "Publish.VersionWithdrawn",
                updated.Semver);
        }
        catch (ApiException exception)
        {
            ErrorMessage = _errors.Describe(exception);
        }
        finally
        {
            IsBusy = false;
            RaiseDerived();
        }
    }

    /// <summary>The builds hanging off one version, in the order the server listed them.</summary>
    private List<GameBuild> BuildsOf(string versionId) => [.. Builds
        .Where(build => string.Equals(build.VersionId, versionId, StringComparison.Ordinal))];

    /// <summary>
    /// A packaging failure is local and specific, and saying which rule was broken is the
    /// difference between fixing it and guessing.
    /// </summary>
    private string Describe(Exception exception) => exception switch
    {
        PublishingException publishing =>
            _localization.Translate("Publish." + publishing.Reason) + " " + publishing.Message,
        ApkException apk => _localization.Translate("Publish.Apk." + apk.Problem),
        _ => _errors.Describe(exception),
    };

    private static readonly string[] ExecutableEndings = [".exe", ".x86_64", ".AppImage"];

    /// <summary>What engines and installers put beside the game, and is never the game.</summary>
    private static readonly string[] Helpers = ["UnityCrashHandler", "CrashReportClient", "unins"];

    private static string? GuessEntrypoint(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return null;
        }

        string[] candidates = [.. Directory.EnumerateFiles(directory)
            .Select(file => Path.GetFileName(file))
            .Where(name => ExecutableEndings.Any(
                    ending => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
                && !Helpers.Any(
                    helper => name.StartsWith(helper, StringComparison.OrdinalIgnoreCase)))];

        return candidates.Length == 1 ? candidates[0] : null;
    }

    partial void OnSelectedGameChanged(Game? value)
    {
        // Choosing a game is asking to see it, and the profile is standing in its place.
        CloseOthers();

        MarkSelectedProduct();
        OnPropertyChanged(nameof(CanOpenGamePage));

        if (value is not null && !_suppressSelectionReload)
        {
            _ = LoadSelectedAsync(value);
        }
    }

    private async Task LoadSelectedAsync(Game game)
    {
        ErrorMessage = null;

        try
        {
            GameDetail detail = await _catalog.GetGameAsync(game.Id).ConfigureAwait(true);

            Selected = detail;

            Builds.Clear();
            foreach (GameBuild build in detail.Builds)
            {
                Builds.Add(build);
            }

            // Builds first: a row is built from its own builds, and the list it reads has to be
            // the new game's rather than the previous one's.
            Versions.Clear();
            foreach (GameVersion version in detail.Versions)
            {
                Versions.Add(new VersionRowViewModel(version, BuildsOf(version.Id)));
            }

            ChooseTarget();

            Editor.Show(detail.Game);
            await Artwork.ShowAsync(detail.Game).ConfigureAwait(true);
            await Devlog.ShowAsync(detail.Game, detail.Versions).ConfigureAwait(true);
        }
        catch (ApiException exception)
        {
            ErrorMessage = _errors.Describe(exception);
        }
        finally
        {
            RaiseDerived();
        }
    }

    /// <summary>
    /// What the form starts from: a new version, unless the newest one is still waiting for its
    /// first build.
    /// </summary>
    private void ChooseTarget()
    {
        _suggestedSemver = NewVersionSemver = string.Empty;
        SuggestVersion();
        SelectedVersion = Versions.FirstOrDefault();
        IsNewVersion = SelectedVersion is not { Published: false, HasReadyBuild: false };
    }

    // --- deleting a build or a version -----------------------------------------------------

    /// <summary>
    /// Arms the deletion of one build. The prompt names the platform, the architecture and the
    /// version it belongs to, because a publisher looking at four rows of "Ready" needs to know
    /// which one is about to go.
    /// </summary>
    [RelayCommand]
    private void AskToDeleteBuild(GameBuild build)
    {
        ErrorMessage = null;
        StatusMessage = null;

        string version = VersionRowFor(build.VersionId)?.Semver ?? build.VersionId;

        PendingDeletion = new PendingDeletion(
            _localization.Translate(
                "Publish.ConfirmDeleteBuild",
                version,
                build.Platform.ToString(),
                build.Architecture.ToString()),
            async cancellationToken =>
            {
                await _publishing.DeleteBuildAsync(build.Id, cancellationToken)
                    .ConfigureAwait(true);

                Builds.Remove(build);
                if (VersionRowFor(build.VersionId) is { } row)
                {
                    row.Builds = BuildsOf(build.VersionId);
                }

                StatusMessage = _localization.Translate("Publish.BuildDeleted");
            });

        RaiseDerived();
    }

    /// <summary>
    /// Arms the deletion of a version. The prompt says **how many builds go with it**: a
    /// version is a container, and deleting one takes everything under it — which is exactly
    /// the part somebody clicking a row labelled "0.3.0" would not otherwise be told.
    /// </summary>
    [RelayCommand]
    private void AskToDeleteVersion(VersionRowViewModel row)
    {
        if (Selected is null)
        {
            return;
        }

        ErrorMessage = null;
        StatusMessage = null;

        int builds = row.Builds.Count;

        PendingDeletion = new PendingDeletion(
            _localization.Translate(
                "Publish.ConfirmDeleteVersion",
                row.Semver,
                builds.ToString(CultureInfo.CurrentCulture)),
            async cancellationToken =>
            {
                await _publishing.DeleteVersionAsync(
                    Selected.Game.Id, row.Id, cancellationToken).ConfigureAwait(true);

                Versions.Remove(row);
                foreach (GameBuild build in BuildsOf(row.Id))
                {
                    Builds.Remove(build);
                }

                ChooseTarget();
                StatusMessage = _localization.Translate("Publish.VersionDeleted");
            });

        RaiseDerived();
    }

    /// <summary>
    /// Arms the deletion of a whole game.
    ///
    /// The prompt has to carry the part the other two do not: the server allows this **even
    /// while other people hold the game in their library**, so nothing refuses it on their
    /// behalf. What they installed keeps working and their updates stop, and a publisher who
    /// only wants the title to stop being visible wants <c>draft</c> instead — which the prompt
    /// names, because it is the reversible thing somebody in this position usually meant.
    /// </summary>
    [RelayCommand]
    private void AskToDeleteGame(Game game)
    {
        ErrorMessage = null;
        StatusMessage = null;

        int versions = Selected is { } detail
            && string.Equals(detail.Game.Id, game.Id, StringComparison.Ordinal)
                ? Versions.Count
                : 0;

        PendingDeletion = new PendingDeletion(
            _localization.Translate(
                "Publish.ConfirmDeleteGame",
                game.Title,
                versions.ToString(CultureInfo.CurrentCulture)),
            async cancellationToken =>
            {
                await _publishing.DeleteGameAsync(game.Id, cancellationToken).ConfigureAwait(true);

                Games.Remove(game);

                // Clearing the selection rather than picking the next row: the children below
                // are all showing a game that no longer exists, and letting the list choose a
                // replacement would silently point a publisher at somebody's other title.
                if (Selected is { } shown
                    && string.Equals(shown.Game.Id, game.Id, StringComparison.Ordinal))
                {
                    ClearSelection();
                }

                StatusMessage = _localization.Translate("Publish.GameDeleted", game.Title);
            });

        RaiseDerived();
    }

    /// <summary>
    /// Puts the page back to "no game selected". <see cref="_suppressSelectionReload"/> is held
    /// while it happens: assigning <see cref="SelectedGame"/> normally means a publisher picked
    /// a game, and null would otherwise start a load of nothing.
    /// </summary>
    private void ClearSelection()
    {
        _suppressSelectionReload = true;
        try
        {
            SelectedGame = null;
        }
        finally
        {
            _suppressSelectionReload = false;
        }

        Selected = null;
        SelectedVersion = null;
        Versions.Clear();
        Builds.Clear();
        ChooseTarget();

        Editor.Show(null);

        // The three tabs are one selection: leaving the artwork and the devlog of a game that
        // is no longer selected — deleted, in the caller above — is how a publisher ends up
        // editing the alt text of a picture belonging to a game that is gone.
        Artwork.Clear();
        Devlog.Clear();
    }

    /// <summary>
    /// The page this was found on: after a sign-out and a sign-in the dashboard was still
    /// showing the previous account's game, selection and all — every field of it fetched with
    /// a token that no longer exists. <see cref="ClearSelection"/> was already the right shape
    /// and nothing called it when the session changed.
    ///
    /// The list goes with the selection, and so do the three forms. A half-typed new game and
    /// a build directory chosen on the previous account's behalf are that account's work: the
    /// next person's dashboard opens empty, as it does on a launcher that has just started.
    /// The platform and architecture go back to what this machine is, which is where the
    /// constructor puts them, because those describe the computer rather than the publisher.
    /// </summary>
    public override void ResetForAccountChange()
    {
        CloseOthers();
        Profile.Clear();
        Tokens.Clear();
        ReplaceBuild = false;
        NewGameIsOther = false;
        NewGameTags.Clear();
        _publishCancellation?.Cancel();

        ClearSelection();
        Games.Clear();

        PendingDeletion = null;
        Progress = null;
        IsBusy = false;
        ErrorMessage = null;
        StatusMessage = null;

        NewGameTitle = string.Empty;
        NewGameSummary = string.Empty;
        NewGameVisibility = GameVisibility.Draft;

        NewVersionStage = BuildStage.Beta;
        NewVersionNotes = string.Empty;
        PublishWhenReady = true;

        BuildName = string.Empty;
        BuildDirectory = string.Empty;
        Entrypoint = string.Empty;
        LaunchArgs = string.Empty;
        ApkPath = string.Empty;
        Apk = null;
        BuildPlatform = _platform.Platform;
        Architecture = _platform.Architecture;

        RaiseDerived();
    }

    [RelayCommand]
    private async Task ConfirmDeletionAsync(CancellationToken cancellationToken)
    {
        if (PendingDeletion is not { } deletion)
        {
            return;
        }

        PendingDeletion = null;
        IsBusy = true;
        RaiseDerived();

        try
        {
            await deletion.ConfirmAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (ApiException exception)
        {
            ErrorMessage = _errors.Describe(exception);
        }
        finally
        {
            IsBusy = false;
            RaiseDerived();
        }
    }

    [RelayCommand]
    private void CancelDeletion()
    {
        PendingDeletion = null;
        RaiseDerived();
    }

    /// <summary>
    /// Replaces the row in the list rather than reloading it. An edit that changed a title has
    /// to be visible above, and refetching every game the publisher owns to learn one field
    /// would make saving a summary cost a page load.
    ///
    /// The reload is suppressed while the row is swapped: assigning <see cref="SelectedGame"/>
    /// is what normally means "the publisher picked another game", and letting a save mean that
    /// would refetch the detail, reload three children, and wipe the "saved" message the
    /// publisher has not read yet.
    /// </summary>
    private void OnGameUpdated(object? sender, Game updated)
    {
        Game? row = Games.FirstOrDefault(game =>
            string.Equals(game.Id, updated.Id, StringComparison.Ordinal));

        _suppressSelectionReload = true;
        try
        {
            if (row is not null)
            {
                Games[Games.IndexOf(row)] = updated;
                SelectedGame = updated;
            }

            if (Selected is { } detail)
            {
                Selected = detail with { Game = updated };
            }
        }
        finally
        {
            _suppressSelectionReload = false;
        }
    }

    /// <summary>A new cover is on the server; the list beside the page still has the old one.</summary>
    private void OnArtworkChanged(object? sender, EventArgs e)
    {
        string cover = Artwork.Cover?.Url ?? string.Empty;
        if (SelectedGame is { } game && game.CoverUrl != cover)
        {
            OnGameUpdated(this, game with { CoverUrl = cover });
        }
    }

    private VersionRowViewModel? VersionRowFor(string versionId) => Versions
        .FirstOrDefault(row => string.Equals(row.Id, versionId, StringComparison.Ordinal));

    partial void OnProgressChanged(PublishProgress? value) => RaiseDerived();

    partial void OnSelectedVersionChanged(VersionRowViewModel? value) => OnTargetChanged();

    partial void OnNewGameTitleChanged(string value) => OnPropertyChanged(nameof(CanCreateGame));

    partial void OnNewVersionSemverChanged(string value) => RaiseDerived();

    partial void OnIsNewVersionChanged(bool value) => OnTargetChanged();

    partial void OnArchitectureChanged(BuildArchitecture value) => OnTargetChanged();

    /// <summary>A yes to replacing one build is not a yes to replacing another.</summary>
    private void OnTargetChanged()
    {
        ReplaceBuild = false;
        RaiseDerived();
    }

    partial void OnBuildDirectoryChanged(string value) => OnPropertyChanged(nameof(CanPublish));

    partial void OnEntrypointChanged(string value) => OnPropertyChanged(nameof(CanPublish));

    partial void OnBuildPlatformChanged(GamePlatform value) => OnTargetChanged();

    private void RaiseDerived()
    {
        OnPropertyChanged(nameof(IsAndroidBuild));
        OnPropertyChanged(nameof(ApkSummary));
        OnPropertyChanged(nameof(ShowApkDebugKeyWarning));
        OnPropertyChanged(nameof(HasPendingDeletion));
        OnPropertyChanged(nameof(IsPublishing));
        OnPropertyChanged(nameof(CanCreateGame));
        OnPropertyChanged(nameof(HasVersions));
        OnPropertyChanged(nameof(TargetSemver));
        OnPropertyChanged(nameof(IsVersionTaken));
        OnPropertyChanged(nameof(IsPlatformTaken));
        OnPropertyChanged(nameof(CanReplaceHere));
        OnPropertyChanged(nameof(MustChooseElsewhere));
        OnPropertyChanged(nameof(IsReplacing));
        OnPropertyChanged(nameof(IsAdding));
        OnPropertyChanged(nameof(CanChooseWhenVisible));
        OnPropertyChanged(nameof(CanPublish));
        OnPropertyChanged(nameof(CanOpenGamePage));
        OnPropertyChanged(nameof(PublishPhaseText));
        OnPropertyChanged(nameof(PublishFraction));
        OnPropertyChanged(nameof(IsPublishProgressIndeterminate));
        OnPropertyChanged(nameof(PublishDetail));
    }
}
