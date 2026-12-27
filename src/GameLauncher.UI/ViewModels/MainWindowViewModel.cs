using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLauncher.Core.Api;
using GameLauncher.Core.Authentication;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Diagnostics;
using GameLauncher.Core.Downloads;
using GameLauncher.Core.Legal;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Models;
using GameLauncher.Core.Updates;
using GameLauncher.UI.Services;

namespace GameLauncher.UI.ViewModels;

/// <summary>What a navigation bar marks as current. A page opened from a list keeps the list's.</summary>
public enum ShellSection
{
    None,
    Library,
    Explore,
    Publishers,
    Developer,
    Settings,
}

/// <summary>
/// Shell view model. Owns the window title, the language picker, the account state and which
/// page is showing.
///
/// Navigation runs one way: the shell knows its children and the children raise events. That
/// keeps the graph acyclic — a child holding a navigator that holds the child is the shape
/// that makes a view model impossible to construct in a test.
/// </summary>
public sealed partial class MainWindowViewModel : ViewModelBase
{
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsStore _settingsStore;
    private readonly IAuthenticationService _authentication;
    private readonly IInstallationService _installations;
    private readonly ICrashReportUploader _crashReports;
    private readonly IUpdateChecker _updateChecker;
    private readonly ILauncherUpdateDownloader _updateDownloader;
    private readonly IUpdateInstaller _updateInstaller;
    private readonly IApplicationShutdown _shutdown;
    private readonly IApiErrorPresenter _errors;
    private readonly IServerCapabilityProvider _capabilities;
    private readonly IPublisherApi _publisherApi;
    private readonly IImageProvider _images;

    private ViewModelBase _documentOpenedFrom;

    /// <summary>
    /// Whose data is on the pages. Compared rather than the event trusted: the session changes
    /// on every token rotation as well, with the same account behind it, and resetting there
    /// would empty the library under somebody's hands roughly once an hour.
    /// </summary>
    private string? _accountId;

    private bool _hasStarted;

    /// <summary>Whose picture was asked for already, so that every page change does not ask again.</summary>
    private string? _avatarAccountId;

    /// <summary>The verified release the banner is about; null when there is nothing to offer.</summary>
    private UpdateCheckResult? _availableUpdate;

    /// <summary>
    /// How to say the update line again. The banner's sentences are built in code rather than
    /// bound through <c>{loc:Tr}</c>, so — like <see cref="WelcomeMessage"/> — they would
    /// otherwise stay in the language they were first written in when somebody switches.
    /// </summary>
    private Func<string>? _updateStatusText;

    [ObservableProperty]
    private string _welcomeMessage = string.Empty;

    [ObservableProperty]
    private LanguageOption _selectedLanguage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedIn))]
    [NotifyPropertyChangedFor(nameof(CanPublish))]
    [NotifyPropertyChangedFor(nameof(MustChangePassword))]
    [NotifyPropertyChangedFor(nameof(CanNavigate))]
    [NotifyPropertyChangedFor(nameof(ShowSidebar))]
    [NotifyPropertyChangedFor(nameof(CanBrowsePublishers))]
    private ViewModelBase _currentPage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowProducts))]
    private ShellSection _section;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountInitial))]
    private string _accountName = string.Empty;

    /// <summary>
    /// The picture of the account's publisher profile. Null for an account that publishes nothing
    /// or chose none, and the initial takes its place.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountAvatar))]
    private Bitmap? _accountAvatar;

    public bool HasAccountAvatar => AccountAvatar is not null;

    /// <summary>
    /// In the launcher with no session, because the server could not be reached and somebody
    /// asked to carry on anyway. The games on this disk are theirs and play perfectly well; the
    /// account's own surfaces — Explore, publishing, settings that talk to a server — are not
    /// offered, because there is nobody to offer them to.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSidebar))]
    private bool _isOfflineGuest;

    /// <summary>
    /// Whether the update line is showing. An update is never applied silently: a swap needs
    /// the launcher to exit, so a silent update is an application closing under the hands of
    /// somebody using it.
    /// </summary>
    [ObservableProperty]
    private bool _updateAvailable;

    [ObservableProperty]
    private string _updateHeadline = string.Empty;

    /// <summary>The release notes, which are a paragraph and not a changelog.</summary>
    [ObservableProperty]
    private string _updateNotes = string.Empty;

    /// <summary>Empty until the download starts; then progress, then the outcome.</summary>
    [ObservableProperty]
    private string _updateStatus = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadUpdateCommand))]
    private bool _canDownloadUpdate;

    public MainWindowViewModel(
        ILocalizationService localization,
        IUserSettingsStore settingsStore,
        LauncherConfiguration configuration,
        IAuthenticationService authentication,
        IInstallationService installations,
        ICrashReportUploader crashReports,
        IUpdateChecker updateChecker,
        ILauncherUpdateDownloader updateDownloader,
        IUpdateInstaller updateInstaller,
        IApplicationShutdown shutdown,
        IApiErrorPresenter errors,
        IServerCapabilityProvider capabilities,
        IPublisherApi publisherApi,
        IImageProvider images,
        LoginViewModel login,
        ExploreViewModel explore,
        PublishersViewModel publishers,
        PublisherPageViewModel publisherPage,
        LibraryViewModel library,
        GameDetailViewModel gameDetail,
        SettingsViewModel settings,
        ChangePasswordViewModel changePassword,
        LegalViewModel legal,
        PublisherDashboard? developer = null)
    {
        _localization = localization;
        _settingsStore = settingsStore;
        _authentication = authentication;
        _installations = installations;
        _crashReports = crashReports;
        _updateChecker = updateChecker;
        _updateDownloader = updateDownloader;
        _updateInstaller = updateInstaller;
        _shutdown = shutdown;
        _errors = errors;
        _capabilities = capabilities;
        _publisherApi = publisherApi;
        _images = images;

        Login = login;
        Explore = explore;
        Publishers = publishers;
        PublisherPage = publisherPage;
        Library = library;
        GameDetail = gameDetail;
        Developer = developer;
        Settings = settings;
        ChangePassword = changePassword;
        Legal = legal;
        _currentPage = login;
        _documentOpenedFrom = login;

        AppName = configuration.AppName;
        Languages = localization.AvailableLanguages;
        _selectedLanguage =
            Languages.FirstOrDefault(
                language => language.CultureName == localization.CurrentCulture.TwoLetterISOLanguageName)
            ?? Languages[0];

        // Every page the shell owns, in one list, because the reset below must not be able to
        // miss one — a page that keeps an account's data after somebody else signs in is the
        // bug this exists for, and the next page added is the one that would forget.
        Pages =
        [
            Login, Explore, Publishers, PublisherPage, Library, GameDetail, Settings,
            ChangePassword, Legal,
            .. Developer is null ? Array.Empty<IAccountScopedPage>() : [Developer],
        ];

        Login.SignedIn += (_, _) => AfterSignInCommand.Execute(null);

        // Not a sign-in and never treated as one: no session exists, and the library will say
        // so. The shell navigates rather than the page, as everywhere else (D17).
        Login.ContinueOfflineRequested += (_, _) => ContinueOfflineCommand.Execute(null);

        // A password change ends with a live session and nothing else pending, so it lands
        // exactly where a sign-in does; cancelling is only ever possible when it was not
        // forced, and then the library is where somebody was on their way to anyway.
        ChangePassword.Changed += (_, _) => ShowLibraryCommand.Execute(null);
        ChangePassword.Cancelled += (_, _) => ShowLibraryCommand.Execute(null);

        Login.DocumentRequested += (_, kind) => ShowDocument(kind, Login);
        Settings.DocumentRequested += (_, kind) => ShowDocument(kind, Settings);
        Legal.BackRequested += (_, _) => CurrentPage = _documentOpenedFrom;

        Explore.GameSelected += async (_, idOrSlug) => await ShowGameAsync(idOrSlug).ConfigureAwait(true);
        Library.GameSelected += async (_, idOrSlug) => await ShowGameAsync(idOrSlug).ConfigureAwait(true);

        Library.InstallRequested += async (_, idOrSlug) =>
        {
            GameDetail.InstallWhenLoaded();
            await ShowGameAsync(idOrSlug).ConfigureAwait(true);
        };

        PublisherPage.GameSelected += async (_, idOrSlug) => await ShowGameAsync(idOrSlug).ConfigureAwait(true);

        Explore.PublisherSelected += async (_, id) => await ShowPublisherAsync(id).ConfigureAwait(true);
        Publishers.PublisherSelected += async (_, id) => await ShowPublisherAsync(id).ConfigureAwait(true);
        GameDetail.PublisherSelected += async (_, id) => await ShowPublisherAsync(id).ConfigureAwait(true);

        // The publisher's dashboard opens the same pages for the same reason, and "back" already
        // works: showing the dashboard records it as the list page to return to.
        if (Developer is not null)
        {
            Developer.GameSelected += async (_, idOrSlug) => await ShowGameAsync(idOrSlug).ConfigureAwait(true);
            Developer.OwnAvatarChanged += (_, avatar) => AccountAvatar = avatar;
            Developer.PublicPageRequested += async (_, id) => await ShowPublisherAsync(id).ConfigureAwait(true);
        }

        GameDetail.FeaturedChanged +=
            async (_, _) => await Explore.LoadFeaturedAsync().ConfigureAwait(true);

        GameDetail.BackRequested += async (_, _) => await GoBackAsync().ConfigureAwait(true);
        PublisherPage.BackRequested += async (_, _) => await GoBackAsync().ConfigureAwait(true);

        _authentication.SessionChanged += (_, args) => OnSessionChanged(args.Session);

        _localization.LanguageChanged += (_, _) => RefreshLocalizedText();
        RefreshLocalizedText();
    }

    public string AppName { get; }

    /// <summary>
    /// The fork's logo, beside the name in the top bar, or null when there is none — which is
    /// the default and is what an unmodified build of this repository shows.
    ///
    /// Typed <c>object</c> for the reason <c>IVideoPlayback.Player</c> is: decoding needs an
    /// initialised Avalonia, so the type belongs to the App layer's composition root and not
    /// to a view model a test constructs without a toolkit. It is set once, before the window
    /// is built, and is observable only so that a later caller cannot set it into a void.
    /// </summary>
    [ObservableProperty]
    private object? _logo;

    /// <summary>
    /// The pages, as the thing that gets reset. Public so a test can hold this list against
    /// the properties below and fail when they disagree.
    /// </summary>
    public IReadOnlyList<IAccountScopedPage> Pages { get; }

    public IReadOnlyList<LanguageOption> Languages { get; }

    public LoginViewModel Login { get; }

    public ExploreViewModel Explore { get; }

    public PublishersViewModel Publishers { get; }

    public PublisherPageViewModel PublisherPage { get; }

    public LibraryViewModel Library { get; }

    public GameDetailViewModel GameDetail { get; }

    /// <summary>Null on a head that does not publish.</summary>
    public PublisherDashboard? Developer { get; }

    public SettingsViewModel Settings { get; }

    public ChangePasswordViewModel ChangePassword { get; }

    public LegalViewModel Legal { get; }

    public bool IsSignedIn => _authentication.IsAuthenticated;

    /// <summary>
    /// Whether the tabs are worth offering: signed in, and not held on the one screen the
    /// server will answer for. A tab that only ever produces a 403 is the dead end this rule
    /// exists to remove, and hiding it is the same answer D61 gives about a button.
    /// </summary>
    public bool CanNavigate => IsSignedIn && !MustChangePassword;

    /// <summary>
    /// The column beside the pages. Not on the screens that only exist to be got past, where it
    /// would be a menu of things that are not available.
    /// </summary>
    public bool ShowSidebar => CanNavigate || IsOfflineGuest;

    /// <summary>While publishing, the list beside the pages is the publisher's products.</summary>
    public bool ShowProducts => Section == ShellSection.Developer && Developer is not null;

    public string AccountInitial => AccountName.Length > 0
        ? AccountName[..1].ToUpper(CultureInfo.CurrentCulture)
        : string.Empty;

    /// <summary>
    /// The section exists only on a server that has publisher pages: on an older one every request
    /// behind it is a 404.
    /// </summary>
    public bool CanBrowsePublishers => CanNavigate && HasPublisherPages;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBrowsePublishers))]
    private bool _hasPublisherPages;

    /// <summary>
    /// Whether the account may reach anything but the password screen. The server refuses every
    /// other route with `password_change_required` until it is done, so the tabs are hidden
    /// rather than left to lead somewhere that only answers no.
    /// </summary>
    public bool MustChangePassword =>
        _authentication.CurrentSession?.User.PasswordChangeRequired ?? false;

    /// <summary>
    /// Advisory, like every client-side permission check: the publish routes refuse the same
    /// account again. Hiding the tab keeps a player from finding a page that only says no.
    /// </summary>
    public bool CanPublish =>
        Developer is not null
        && IsSignedIn
        && !MustChangePassword
        && _authentication.HasPermission(Permissions.GamePublish);

    /// <summary>
    /// How to return to each page passed through since the last list, the nearest on top. A game
    /// leads to its publisher and a publisher to another game, and both are one page each showing
    /// whatever was last asked of it, so going back may mean asking again.
    /// </summary>
    private readonly Stack<Func<Task>> _back = new();

    /// <summary>How to return to the page showing now. Null where "back" must never land.</summary>
    private Func<Task>? _here;

    private string? _shownGame;

    private string? _shownPublisher;

    /// <summary>
    /// Restores the stored session before the first frame is meaningful. A launcher that
    /// asked for a password every time it started would not be worth signing into.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        // Before anything else, and never a reason to fail startup: what a previous run left
        // half done is recorded now, so the library and the game page describe what is really
        // on disk rather than what the launcher was told last time it was alive.
        try
        {
            await _installations.RecoverAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Nothing here is worth a blank window.
        }

        _hasStarted = true;

        // Before signing in, because a report is sent without a session and the crashes worth
        // having are often the ones that happened on the sign-in screen. Never awaited for its
        // result and never able to fail the start: it swallows everything itself.
        await _crashReports.UploadPendingAsync(cancellationToken).ConfigureAwait(true);

        bool restored;
        try
        {
            restored = await _authentication.RestoreAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (Core.Api.ApiException)
        {
            // A last resort rather than the offline path: an unreachable server keeps the
            // stored session and reports success, and the library falls back to what is on
            // disk. Anything that still throws here is a failure nobody has a story for, and
            // the sign-in screen is the only honest thing left to show.
            restored = false;
        }

        if (restored)
        {
            await AfterSignInAsync(cancellationToken).ConfigureAwait(true);
        }
        else
        {
            // Only when the sign-in screen is what somebody is about to look at: it decides
            // whether to offer "forgotten your password?", and asking on a start-up that goes
            // straight to the library would be a request for a button nobody will see.
            await Login.LoadAsync(cancellationToken).ConfigureAwait(true);
        }

        // Last, and for the same reason the crash uploader can never throw: a launcher that
        // would not open because it could not reach the update route would be the worst
        // possible outcome of this feature. The checker swallows everything itself.
        await CheckForUpdatesAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// Announces a newer launcher, and announces nothing else. A check that found nothing, one
    /// this build never made because no signing key is compiled in, and one that failed are all
    /// silence: none of the three is something the person in front of the window can act on.
    /// </summary>
    private async Task CheckForUpdatesAsync(CancellationToken cancellationToken)
    {
        UpdateCheckResult result = await _updateChecker.CheckAsync(cancellationToken)
            .ConfigureAwait(true);

        if (!result.IsAvailable)
        {
            return;
        }

        _availableUpdate = result;
        UpdateNotes = result.Release!.Notes;
        _updateStatusText = null;
        CanDownloadUpdate = true;
        UpdateAvailable = true;
        RefreshLocalizedText();
    }

    /// <summary>
    /// Fetches the archive, refuses bytes that are not the ones the signed document named,
    /// unpacks it, starts the updater and closes this launcher — which is the last of those
    /// steps and the one the helper is waiting for.
    ///
    /// It is a button and never a timer. A swap requires this process to exit, so a silent
    /// update is an application closing under the hands of somebody using it.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDownloadUpdate))]
    private async Task DownloadUpdateAsync(CancellationToken cancellationToken)
    {
        if (_availableUpdate is not { Release: { } release })
        {
            return;
        }

        CanDownloadUpdate = false;
        SetUpdateStatus(() => _localization.Translate("Update.Downloading", 0));

        // A paced report can arrive after the transfer, over what the line says by then.
        bool transferring = true;

        try
        {
            string archive = await _updateDownloader
                .DownloadAsync(
                    release,
                    _availableUpdate.ArtifactUrl,
                    new PacedProgress<long>(transferred =>
                    {
                        if (transferring)
                        {
                            OnUpdateTransferred(transferred);
                        }
                    }),
                    cancellationToken)
                .ConfigureAwait(true);

            transferring = false;

            SetUpdateStatus(() => _localization.Translate(
                "Update.Restarting", release.Version.ToString(), AppName));

            await _updateInstaller.StartAsync(release, archive, cancellationToken)
                .ConfigureAwait(true);

            // Nothing after this line runs for long: the updater is waiting for this process
            // id to be gone before it touches a single file.
            _shutdown.Shutdown();
        }
        catch (Exception exception)
        {
            // Offered again rather than disarmed: an interrupted transfer, a host serving the
            // wrong bytes and an archive refused for the names inside it are all worth one more
            // press, and every one of those refusals happens again identically. A phone's user
            // can also decline the system's confirmation, which arrives here as a cancellation.
            transferring = false;
            SetUpdateStatus(() => _errors.Describe(exception));
            CanDownloadUpdate = true;
        }
    }

    private void SetUpdateStatus(Func<string> render)
    {
        _updateStatusText = render;
        UpdateStatus = render();
    }

    /// <summary>Puts the line away for this run. The next start asks again.</summary>
    [RelayCommand]
    private void DismissUpdate() => UpdateAvailable = false;

    private void OnUpdateTransferred(long transferred)
    {
        if (_availableUpdate?.Release is not { Size: > 0 } release)
        {
            return;
        }

        int percent = (int)Math.Clamp(transferred * 100 / release.Size, 0, 100);
        OnUiThread(() => SetUpdateStatus(
            () => _localization.Translate("Update.Downloading", percent)));
    }

    /// <summary>
    /// Where a launcher goes once a session exists — the library, unless the session says the
    /// password is somebody else's choice, in which case there is exactly one screen the
    /// server will answer for.
    ///
    /// One place rather than two: the restore at start-up and the sign-in button both arrive
    /// here, and a rule enforced in one of them is a rule the other forgets.
    /// </summary>
    [RelayCommand]
    private async Task AfterSignInAsync(CancellationToken cancellationToken)
    {
        if (MustChangePassword)
        {
            ShowForcedPasswordChange();
            return;
        }

        await ShowLibraryAsync(cancellationToken).ConfigureAwait(true);
    }

    private void ShowForcedPasswordChange()
    {
        ChangePassword.IsForced = true;
        CurrentPage = ChangePassword;

        // Deliberately not remembered as a list page: "back" from anywhere must never land on
        // a screen that only exists until it is finished.
        ForgetHistory();
    }

    /// <summary>
    /// Into the library with nobody signed in. It is the same page: it reads the install store
    /// first and unconditionally (D29), so what it shows is what this machine can play, under
    /// the banner that says the rest of the library is not here.
    /// </summary>
    [RelayCommand]
    private async Task ContinueOfflineAsync(CancellationToken cancellationToken)
    {
        IsOfflineGuest = true;
        await ShowLibraryAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// Back to the sign-in screen from the offline library, which is the only way out of it —
    /// there is no session to sign out of. It asks the server its one question again, which is
    /// also how somebody finds out the network came back.
    /// </summary>
    [RelayCommand]
    private async Task ShowLoginAsync(CancellationToken cancellationToken)
    {
        IsOfflineGuest = false;
        CurrentPage = Login;
        ForgetHistory();
        await Login.LoadAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ShowLibraryAsync(CancellationToken cancellationToken)
    {
        ShowList(Library, ShellSection.Library);
        await Library.LoadAsync(cancellationToken).ConfigureAwait(true);
        await RefreshPublisherPagesAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ShowExploreAsync(CancellationToken cancellationToken)
    {
        ShowList(Explore, ShellSection.Explore);
        MarkOwnedGames();
        await Explore.LoadAsync(cancellationToken).ConfigureAwait(true);
        await Explore.LoadFeaturedAsync(cancellationToken).ConfigureAwait(true);
        await Explore.LoadRecentAsync(cancellationToken).ConfigureAwait(true);
        await RefreshPublisherPagesAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ShowPublishersAsync(CancellationToken cancellationToken)
    {
        ShowList(Publishers, ShellSection.Publishers);
        await Publishers.LoadAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ShowDeveloperAsync(CancellationToken cancellationToken)
    {
        if (Developer is null)
        {
            return;
        }

        ShowList(Developer, ShellSection.Developer);
        await Developer.LoadAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>The ordinary way in, for somebody who simply wants a new password.</summary>
    [RelayCommand]
    private void ShowChangePassword()
    {
        ChangePassword.IsForced = false;
        CurrentPage = ChangePassword;
    }

    [RelayCommand]
    private async Task ShowSettingsAsync(CancellationToken cancellationToken)
    {
        // Not remembered as the list page: "back" from a game should never land in settings.
        Section = ShellSection.Settings;
        CurrentPage = Settings;
        await Settings.LoadAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// A document over the page that asked for it. Going back shows that page as it was, because
    /// somebody half-way through registering has a form filled in.
    /// </summary>
    private void ShowDocument(LegalDocumentKind kind, ViewModelBase from)
    {
        _documentOpenedFrom = from;
        Legal.Show(kind);
        CurrentPage = Legal;
    }

    [RelayCommand]
    private async Task SignOutAsync(CancellationToken cancellationToken)
    {
        await _authentication.SignOutAsync(cancellationToken).ConfigureAwait(true);
        CurrentPage = Login;
        ForgetHistory();

        // The sign-in screen is on screen again and a different server may be behind the next
        // password, so its one question is asked again rather than answered from a run ago.
        await Login.LoadAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>
    /// Persists the choice so the launcher opens in the same language next time. Failing to
    /// save a preference must never surface as an error to the user.
    /// </summary>
    [RelayCommand]
    private async Task ChangeLanguageAsync(LanguageOption? language)
    {
        if (language is null || !_localization.TrySetLanguage(language.CultureName))
        {
            return;
        }

        SelectedLanguage = language;

        UserSettings settings = await _settingsStore.LoadAsync().ConfigureAwait(false);
        await _settingsStore.SaveAsync(settings with { Language = language.CultureName })
            .ConfigureAwait(false);
    }

    private Task ShowGameAsync(string idOrSlug) =>
        OpenAsync(() => ReturnToGameAsync(idOrSlug), () => _shownGame = null);

    private Task ShowPublisherAsync(string publisherId) =>
        OpenAsync(() => ReturnToPublisherAsync(publisherId), () => _shownPublisher = null);

    /// <summary>Opens a page over the one showing, asking again even for what it last showed.</summary>
    private Task OpenAsync(Func<Task> show, Action forgetShown)
    {
        if (_here is { } here)
        {
            _back.Push(here);
        }

        _here = show;
        forgetShown();
        return show();
    }

    private async Task ReturnToGameAsync(string idOrSlug)
    {
        CurrentPage = GameDetail;
        Library.MarkOpen(idOrSlug);
        if (_shownGame != idOrSlug)
        {
            _shownGame = idOrSlug;
            await GameDetail.LoadAsync(idOrSlug).ConfigureAwait(true);
        }
    }

    private async Task ReturnToPublisherAsync(string publisherId)
    {
        CurrentPage = PublisherPage;
        if (_shownPublisher != publisherId)
        {
            _shownPublisher = publisherId;
            await PublisherPage.ShowAsync(publisherId).ConfigureAwait(true);
        }
    }

    /// <summary>A page of the menu, which starts the way back afresh.</summary>
    private void ShowList(ViewModelBase page, ShellSection section)
    {
        ForgetHistory();
        Section = section;
        CurrentPage = page;
        _here = () =>
        {
            Section = section;
            CurrentPage = page;

            if (page == Explore)
            {
                MarkOwnedGames();
            }

            // The game behind may have been installed or removed on the way.
            return page == Library ? Library.RefreshInstallsAsync() : Task.CompletedTask;
        };
    }

    /// <summary>
    /// The phone's Back. False means there is nothing to go back to, and the system leaves the
    /// launcher as it leaves any application.
    /// </summary>
    public bool HandleBack()
    {
        switch (CurrentPage)
        {
            case GameDetailViewModel { NeedsInstallPermission: true }:
                GameDetail.DeclineInstallPermissionCommand.Execute(null);
                return true;

            case GameDetailViewModel { IsPlayingVideo: true }:
                GameDetail.StopVideoCommand.Execute(null);
                return true;

            case GameDetailViewModel { IsViewingScreenshot: true }:
                GameDetail.CloseScreenshotCommand.Execute(null);
                return true;

            case GameDetailViewModel:
                GameDetail.BackCommand.Execute(null);
                return true;

            case PublisherPageViewModel:
                PublisherPage.BackCommand.Execute(null);
                return true;

            case ChangePasswordViewModel when ChangePassword.CanCancel:
                ChangePassword.CancelCommand.Execute(null);
                return true;

            case LegalViewModel:
                Legal.BackCommand.Execute(null);
                return true;

            case ExploreViewModel or PublishersViewModel or SettingsViewModel:
                ShowLibraryCommand.Execute(null);
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// The launcher is in front again. On a phone everything it knows about what is installed can
    /// have changed meanwhile.
    /// </summary>
    public async Task ResumeAsync()
    {
        if (!_hasStarted)
        {
            return;
        }

        try
        {
            await _installations.RecoverAsync().ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return;
        }

        await GameDetail.ResumeAsync().ConfigureAwait(true);

        if (CurrentPage == Library)
        {
            await Library.RefreshInstallsAsync().ConfigureAwait(true);
        }
    }

    private void MarkOwnedGames()
    {
        HashSet<string> owned = [.. Library.Games.Select(card => card.Game.Id)];
        Explore.MarkOwned(owned.Contains);
    }

    /// <summary>
    /// The launcher is behind something else. On a phone that is the same as leaving the page, and
    /// a trailer must not go on under another application.
    /// </summary>
    public void Suspend() => StopVideo();

    /// <summary>
    /// Every way of leaving the game's page ends here, the menu included, which the page itself
    /// never hears of.
    /// </summary>
    partial void OnCurrentPageChanged(ViewModelBase value)
    {
        if (value != GameDetail)
        {
            StopVideo();
        }

        Library.MarkOpen(value == GameDetail ? _shownGame : null);
    }

    private void StopVideo()
    {
        if (GameDetail.IsPlayingVideo)
        {
            GameDetail.StopVideoCommand.Execute(null);
        }
    }

    private Task GoBackAsync()
    {
        if (!_back.TryPop(out Func<Task>? previous))
        {
            ShowList(Library, ShellSection.Library);
            return Task.CompletedTask;
        }

        _here = previous;
        return previous();
    }

    private void ForgetHistory()
    {
        _back.Clear();
        _here = null;
    }

    private async Task RefreshPublisherPagesAsync(CancellationToken cancellationToken)
    {
        ServerCapabilities server = await _capabilities
            .GetAsync(cancellationToken)
            .ConfigureAwait(true);

        HasPublisherPages = server.Publishers.Supported;
        GameDetail.CanOpenPublisher = HasPublisherPages;
        GameDetail.ServerFeaturesGames = server.Catalog.Featured;

        if (HasPublisherPages && _authentication.HasPermission(Permissions.GamePublish))
        {
            await LoadAccountAvatarAsync(cancellationToken).ConfigureAwait(true);
        }
    }

    private async Task LoadAccountAvatarAsync(CancellationToken cancellationToken)
    {
        string? accountId = _authentication.CurrentSession?.User.Id;
        if (accountId is null || accountId == _avatarAccountId)
        {
            return;
        }

        _avatarAccountId = accountId;
        try
        {
            PublisherProfile profile = await _publisherApi
                .GetOwnAsync(cancellationToken)
                .ConfigureAwait(true);

            Bitmap? avatar = await _images
                .GetAsync(profile.AvatarUrl, cancellationToken)
                .ConfigureAwait(true);

            // Somebody else may have signed in while it was on its way.
            if (_avatarAccountId == accountId)
            {
                AccountAvatar = avatar;
            }
        }
        catch (Exception exception) when (exception is ApiException or OperationCanceledException)
        {
            // The initial stays, and the next page asks again.
            _avatarAccountId = null;
        }
    }

    /// <summary>
    /// Everything that follows touches bound properties and re-evaluates bound commands, and
    /// the event that starts it does **not** arrive on the UI thread: `AuthenticationService`
    /// awaits its token store with `ConfigureAwait(false)`, so a sign-in publishes from the
    /// thread pool. `Button.get_Command()` then throws "the calling thread cannot access this
    /// object", which is an unhandled exception on a pool thread — the launcher does not show
    /// an error, it closes. Marshalled here, once, rather than at each of the callees.
    /// </summary>
    private void OnSessionChanged(AuthSession? session) =>
        OnUiThread(() => ApplySessionChange(session));

    private void ApplySessionChange(AuthSession? session)
    {
        AccountName = session?.User.DisplayName ?? string.Empty;

        // A session ends the offline visit, whichever way it arrived.
        if (session is not null)
        {
            IsOfflineGuest = false;
        }
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(CanPublish));
        OnPropertyChanged(nameof(MustChangePassword));
        OnPropertyChanged(nameof(CanNavigate));
        OnPropertyChanged(nameof(ShowSidebar));
        OnPropertyChanged(nameof(CanBrowsePublishers));

        // The pages live as long as the window and keep what they were shown, which is right
        // for one account and wrong for the next: the dashboard was still showing the previous
        // publisher's game after a sign-out and a sign-in. Keyed on *who*, not on the event —
        // a rotated token is the same person and must change nothing on screen.
        string? accountId = session?.User.Id;
        if (!string.Equals(accountId, _accountId, StringComparison.Ordinal))
        {
            _accountId = accountId;
            _avatarAccountId = null;
            AccountAvatar = null;
            ForgetHistory();
            _shownGame = null;
            _shownPublisher = null;

            foreach (IAccountScopedPage page in Pages)
            {
                page.ResetForAccountChange();
            }
        }

        if (session is null)
        {
            IsOfflineGuest = false;
            CurrentPage = Login;
        }
    }

    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        // A box that is leaving the screen loses its list first and writes null here.
        if (value is null)
        {
            SelectedLanguage = Languages.First(
                language => language.CultureName == _localization.CurrentCulture.TwoLetterISOLanguageName);
            return;
        }

        if (value.CultureName != _localization.CurrentCulture.TwoLetterISOLanguageName)
        {
            ChangeLanguageCommand.Execute(value);
        }
    }

    private void RefreshLocalizedText()
    {
        WelcomeMessage = _localization.Translate("Shell.Welcome", AppName);

        if (_availableUpdate?.Release is { } release)
        {
            UpdateHeadline = _localization.Translate(
                "Update.Available", release.Version.ToString(), AppName);
            UpdateStatus = _updateStatusText?.Invoke() ?? string.Empty;
        }
    }
}
