using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLauncher.App.Services;
using GameLauncher.Core.Api;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Models;

namespace GameLauncher.App.ViewModels;

/// <summary>One publisher in the list.</summary>
public sealed partial class PublisherCardViewModel(
    PublisherProfile profile, ILocalizationService localization) : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAvatar))]
    private Bitmap? _avatar;

    public PublisherProfile Profile { get; } = profile;

    public string DisplayName => Profile.DisplayName;

    public string Bio => Profile.Bio;

    public string Products => ProductCounts(Profile, localization);

    public bool HasAvatar => Avatar is not null;

    public string Initial => InitialOf(DisplayName);

    public async Task LoadAvatarAsync(
        IImageProvider images, CancellationToken cancellationToken = default) =>
        Avatar = await images.GetAsync(Profile.AvatarUrl, cancellationToken).ConfigureAwait(true);

    /// <summary>Drawn where the picture would be, as a card does without its cover.</summary>
    public static string InitialOf(string name) =>
        name.Length > 0 ? name[..1].ToUpper(CultureInfo.CurrentCulture) : "?";

    /// <summary>
    /// "Games: 3 · Other: 1". Labels and numbers rather than a sentence, so that no language has
    /// to decline "1 games".
    /// </summary>
    public static string ProductCounts(PublisherProfile profile, ILocalizationService localization)
    {
        List<string> parts = [];
        if (profile.GameCount > 0)
        {
            parts.Add(localization.Translate("Publishers.GameCount", profile.GameCount));
        }

        if (profile.OtherCount > 0)
        {
            parts.Add(localization.Translate("Publishers.OtherCount", profile.OtherCount));
        }

        return string.Join(" · ", parts);
    }
}

/// <summary>Everybody who has published something on this server, to look through or search.</summary>
public sealed partial class PublishersViewModel(
    IPublisherApi publishers,
    IApiErrorPresenter errors,
    ILocalizationService localization,
    IImageProvider images,
    TimeProvider time)
    : PagedListViewModel<PublisherProfile, PublisherCardViewModel>(errors, localization, time),
        IAccountScopedPage
{
    public event EventHandler<string>? PublisherSelected;

    [RelayCommand]
    private void OpenPublisher(PublisherCardViewModel? card)
    {
        if (card is not null)
        {
            PublisherSelected?.Invoke(this, card.Profile.Id);
        }
    }

    protected override Task<PagedResult<PublisherProfile>> RequestAsync(
        int page, CancellationToken cancellationToken) =>
        publishers.ListAsync(SearchText, page, cancellationToken);

    protected override PublisherCardViewModel CreateCard(PublisherProfile item) =>
        new(item, Localization);

    protected override Task LoadPictureAsync(
        PublisherCardViewModel card, CancellationToken cancellationToken) =>
        card.LoadAvatarAsync(images, cancellationToken);

    public void ResetForAccountChange() => ResetList();
}
