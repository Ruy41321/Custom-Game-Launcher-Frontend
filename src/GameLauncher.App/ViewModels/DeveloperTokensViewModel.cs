using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLauncher.Core.Api;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Models;
using GameLauncher.Core.Platform;
using GameLauncher.UI.ViewModels;

namespace GameLauncher.App.ViewModels;

/// <summary>
/// The credentials a developer gives to their own programs: a script, or the AI that publishes for
/// them. A child of the dashboard beside the profile, because a token belongs to the person and may
/// reach several games.
/// </summary>
public sealed partial class DeveloperTokensViewModel(
    IDeveloperTokenApi tokens,
    IServerCapabilityProvider capabilities,
    LauncherConfiguration configuration,
    IRuntimePlatform platform,
    IApiErrorPresenter errors,
    ILocalizationService localization) : ViewModelBase
{
    private static readonly int[] Lifetimes = [7, 30, 90, 180, 365];

    private bool _isApplyingPreset;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isCreating;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    private string _name = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PresetHint))]
    private TokenPreset _preset = TokenPreset.Drafts;

    /// <summary>Selected games unless said otherwise: the narrower choice is the default one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    [NotifyPropertyChangedFor(nameof(GamesIndex))]
    private bool _allGames;

    [ObservableProperty]
    private TokenLifetime? _lifetime;

    /// <summary>
    /// The one time the secret is on screen. Null again as soon as the developer has put it away.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSecret))]
    private string? _secret;

    public bool HasSecret => Secret is not null;

    /// <summary>The build of <c>gldev</c> for the computer the launcher is running on.</summary>
    public Uri? ToolLink { get; } = DeveloperToolsConfiguration.Link(platform.Platform switch
    {
        GamePlatform.Windows => configuration.DeveloperTools.WindowsUrl,
        GamePlatform.Linux => configuration.DeveloperTools.LinuxUrl,
        _ => null,
    });

    public Uri? GuideLink { get; } =
        DeveloperToolsConfiguration.Link(configuration.DeveloperTools.GuideUrl);

    public bool HasTool => ToolLink is not null;

    public bool HasGuide => GuideLink is not null;

    /// <summary>What to tell an AI that has never heard of any of this.</summary>
    public string? GuideRequest => GuideLink is { } guide
        ? localization.Translate("Token.GuideRequest", guide.AbsoluteUri)
        : null;

    public IReadOnlyList<TokenPreset> Presets { get; } = Enum.GetValues<TokenPreset>();

    public string PresetHint => localization.Translate($"TokenPreset.{Preset}.Hint");

    /// <summary><see cref="AllGames"/> for the two segments of the form.</summary>
    public int GamesIndex
    {
        get => AllGames ? 1 : 0;
        set => AllGames = value == 1;
    }

    public ObservableCollection<TokenScopeOption> Scopes { get; } = [];

    public ObservableCollection<TokenGameOption> Games { get; } = [];

    public ObservableCollection<TokenLifetime> LifetimeOptions { get; } = [];

    public ObservableCollection<DeveloperTokenRow> Tokens { get; } = [];

    public bool HasTokens => Tokens.Count > 0;

    public bool HasGames => Games.Count > 0;

    /// <summary>A token that may start a game needs none to begin with.</summary>
    public bool CanCreate => !IsBusy
        && Name.Trim().Length > 0
        && (AllGames
            || Games.Any(game => game.IsSelected)
            || Scopes.Any(scope => scope is { Name: TokenScopes.CreateGames, IsSelected: true }));

    public void Clear()
    {
        Secret = null;
        IsCreating = false;
        IsBusy = false;
        ErrorMessage = null;
        StatusMessage = null;
        Name = string.Empty;
        Games.Clear();
        Scopes.Clear();
        LifetimeOptions.Clear();
        Tokens.Clear();
        OnPropertyChanged(nameof(HasTokens));
        OnPropertyChanged(nameof(HasGames));
    }

    /// <param name="games">The developer's own, drafts included.</param>
    /// <param name="selected">The one being worked on, which the form starts from.</param>
    public async Task LoadAsync(
        IEnumerable<Game> games, Game? selected, CancellationToken cancellationToken = default)
    {
        Clear();
        foreach (Game game in games)
        {
            Games.Add(new TokenGameOption(game, OnChoiceChanged)
            {
                IsSelected = string.Equals(game.Id, selected?.Id, StringComparison.Ordinal),
            });
        }

        ServerCapabilities server = await capabilities.GetAsync(cancellationToken).ConfigureAwait(true);
        foreach (string scope in TokenScopes.All.Where(server.DeveloperTokens.Scopes.Contains))
        {
            Scopes.Add(new TokenScopeOption(scope, localization, OnScopeChanged));
        }

        foreach (int days in Lifetimes.Where(days => days <= server.DeveloperTokens.MaxLifetimeDays))
        {
            LifetimeOptions.Add(new TokenLifetime(
                days,
                localization.Translate("Token.Days", days.ToString(CultureInfo.CurrentCulture))));
        }

        Lifetime = LifetimeOptions.FirstOrDefault(
            option => option.Days == server.DeveloperTokens.DefaultLifetimeDays)
            ?? LifetimeOptions.LastOrDefault();

        AllGames = false;
        ApplyPreset(TokenPreset.Drafts);
        OnPropertyChanged(nameof(HasGames));
        await RunAsync(() => RefreshAsync(cancellationToken)).ConfigureAwait(true);
    }

    [RelayCommand]
    private void Start()
    {
        StatusMessage = null;
        ErrorMessage = null;
        IsCreating = true;
    }

    [RelayCommand]
    private void Abandon() => IsCreating = false;

    [RelayCommand]
    private Task CreateAsync(CancellationToken cancellationToken) => !CanCreate
        ? Task.CompletedTask
        : RunAsync(async () =>
        {
            CreatedDeveloperToken created = await tokens.CreateAsync(
                new CreateDeveloperTokenRequest
                {
                    Name = Name.Trim(),
                    Scopes = [.. Scopes.Where(scope => scope.IsSelected).Select(scope => scope.Name)],
                    AllGames = AllGames,
                    GameIds = AllGames
                        ? []
                        : [.. Games.Where(game => game.IsSelected).Select(game => game.Game.Id)],
                    ExpiresInDays = Lifetime?.Days ?? 0,
                },
                cancellationToken).ConfigureAwait(true);

            // First, whatever happens to the list: nobody can show it again.
            Secret = created.Secret;
            IsCreating = false;
            Name = string.Empty;
            await RefreshAsync(cancellationToken).ConfigureAwait(true);
        });

    [RelayCommand]
    private void ForgetSecret() => Secret = null;

    /// <summary>The first press asks, on the row itself, and the second one does it.</summary>
    [RelayCommand]
    private void AskToRevoke(DeveloperTokenRow row)
    {
        foreach (DeveloperTokenRow other in Tokens)
        {
            other.IsConfirming = other == row;
        }
    }

    [RelayCommand]
    private static void KeepToken(DeveloperTokenRow row) => row.IsConfirming = false;

    [RelayCommand]
    private Task RevokeAsync(DeveloperTokenRow row) => RunAsync(async () =>
    {
        await tokens.RevokeAsync(row.Token.Id).ConfigureAwait(true);
        StatusMessage = localization.Translate("Token.Revoked", row.Token.Name);
        await RefreshAsync(CancellationToken.None).ConfigureAwait(true);
    });

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<DeveloperToken> mine = await tokens.ListAsync(cancellationToken).ConfigureAwait(true);
        Tokens.Clear();
        foreach (DeveloperToken token in mine
            .OrderBy(token => token.Status != DeveloperTokenStatus.Active)
            .ThenByDescending(token => token.CreatedAt))
        {
            Tokens.Add(new DeveloperTokenRow(token, localization));
        }

        OnPropertyChanged(nameof(HasTokens));
    }

    partial void OnPresetChanged(TokenPreset value) => ApplyPreset(value);

    private void ApplyPreset(TokenPreset preset)
    {
        Preset = preset;
        if (_isApplyingPreset || preset == TokenPreset.Custom)
        {
            return;
        }

        _isApplyingPreset = true;
        IReadOnlyList<string> chosen = TokenPresets.ScopesOf(preset);
        foreach (TokenScopeOption scope in Scopes)
        {
            scope.IsSelected = scope.IsAlwaysOn || chosen.Contains(scope.Name);
        }

        _isApplyingPreset = false;
        OnPropertyChanged(nameof(CanCreate));
    }

    /// <summary>The preset follows the boxes, so that its name is always true of them.</summary>
    private void OnScopeChanged()
    {
        if (_isApplyingPreset)
        {
            return;
        }

        HashSet<string> chosen = [.. Scopes.Where(scope => scope.IsSelected).Select(scope => scope.Name)];
        _isApplyingPreset = true;
        Preset = Presets.FirstOrDefault(
            preset => preset != TokenPreset.Custom
                && chosen.SetEquals(TokenPresets.ScopesOf(preset)),
            TokenPreset.Custom);
        _isApplyingPreset = false;
        OnChoiceChanged();
    }

    private void OnChoiceChanged() => OnPropertyChanged(nameof(CanCreate));

    private async Task RunAsync(Func<Task> work)
    {
        IsBusy = true;
        ErrorMessage = null;
        StatusMessage = null;

        try
        {
            await work().ConfigureAwait(true);
        }
        catch (ApiException exception)
        {
            ErrorMessage = errors.Describe(exception);
        }
        finally
        {
            IsBusy = false;
        }
    }
}

public sealed record TokenLifetime(int Days, string Text);

/// <summary>One permission of the form.</summary>
public sealed partial class TokenScopeOption(
    string name, ILocalizationService localization, Action changed) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected = name == TokenScopes.Read;

    public string Name { get; } = name;

    /// <summary>Nothing else is of any use to a program that cannot see the games.</summary>
    public bool IsAlwaysOn => Name == TokenScopes.Read;

    public string Title => localization.Translate("TokenScope." + Name);

    public string Hint => localization.Translate($"TokenScope.{Name}.Hint");

    partial void OnIsSelectedChanged(bool value) => changed();
}

public sealed partial class TokenGameOption(Game game, Action changed) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public Game Game { get; } = game;

    partial void OnIsSelectedChanged(bool value) => changed();
}

/// <summary>One token of the list. The sentences are made here, where a test can read them.</summary>
public sealed partial class DeveloperTokenRow(DeveloperToken token, ILocalizationService localization)
    : ObservableObject
{
    [ObservableProperty]
    private bool _isConfirming;

    public DeveloperToken Token { get; } = token;

    public bool IsActive => Token.Status == DeveloperTokenStatus.Active;

    /// <summary>Enough of the secret to tell which one a script has.</summary>
    public string Hint => Token.Hint + "…";

    public string ScopesText => string.Join(
        ", ", Token.Scopes.Select(scope => localization.Translate("TokenScope." + scope)));

    public string GamesText => Token.AllGames
        ? localization.Translate("Token.AllGames")
        : Token.Games.Count == 0
            ? localization.Translate("Token.OwnGamesOnly")
            : string.Join(", ", Token.Games.Select(game => game.Title));

    public string DatesText => string.Join(" · ",
        Token.LastUsedAt is { } used
            ? localization.Translate("Token.LastUsed", Date(used, "g"))
            : localization.Translate("Token.NeverUsed"),
        Token.Status switch
        {
            DeveloperTokenStatus.Revoked => localization.Translate("Token.IsRevoked"),
            DeveloperTokenStatus.Expired => localization.Translate("Token.IsExpired", Date(Token.ExpiresAt, "d")),
            _ => localization.Translate("Token.Expires", Date(Token.ExpiresAt, "d")),
        });

    private static string Date(DateTimeOffset moment, string format) =>
        moment.ToLocalTime().ToString(format, CultureInfo.CurrentCulture);
}
