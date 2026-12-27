using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLauncher.App.Services;
using GameLauncher.Core.Api;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Media;
using GameLauncher.Core.Models;
using GameLauncher.UI.Services;
using GameLauncher.UI.ViewModels;

namespace GameLauncher.App.ViewModels;

/// <summary>
/// A publisher's own public page, from the side that writes it. A child of the dashboard like the
/// game's own tabs, and beside them rather than among them: it belongs to the person and not to
/// the selected game.
/// </summary>
public sealed partial class ProfileEditorViewModel(
    IPublisherApi publishers,
    IServerCapabilityProvider capabilities,
    IApiErrorPresenter errors,
    ILocalizationService localization,
    IFilePicker files,
    IImageProvider images) : ViewModelBase
{
    private ServerCapabilities _limits = ServerCapabilities.Fallback;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProfile))]
    [NotifyPropertyChangedFor(nameof(HasAvatar))]
    [NotifyPropertyChangedFor(nameof(IsPublic))]
    [NotifyPropertyChangedFor(nameof(ShowNotPublic))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private PublisherProfile? _profile;

    [ObservableProperty]
    private Bitmap? _avatar;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LengthText))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private string _bio = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    [NotifyPropertyChangedFor(nameof(HasProfile))]
    [NotifyPropertyChangedFor(nameof(HasAvatar))]
    private bool _isBusy;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string? _statusMessage;

    /// <summary>Raised when the publisher asks to see the page the way others see it.</summary>
    public event EventHandler<string>? PublicPageRequested;

    /// <summary>The picture was changed here. Not raised for one that was only read.</summary>
    public event EventHandler<Bitmap?>? AvatarChanged;

    public bool HasProfile => Profile is not null && !IsBusy;

    public bool HasAvatar => Profile is { AvatarUrl.Length: > 0 } && !IsBusy;

    /// <summary>The page exists for others only once there is something on it.</summary>
    public bool IsPublic => Profile is { } profile && profile.GameCount + profile.OtherCount > 0;

    public bool ShowNotPublic => Profile is not null && !IsPublic;

    public string LengthText => string.Create(
        CultureInfo.CurrentCulture, $"{Length} / {_limits.Publishers.MaxBioLength}");

    public bool CanSave => Profile is { } profile
        && !IsBusy
        && Length <= _limits.Publishers.MaxBioLength
        && !string.Equals(
            PublisherProfile.NormalizeBio(Bio), profile.Bio, StringComparison.Ordinal);

    private int Length => PublisherProfile.BioLength(PublisherProfile.NormalizeBio(Bio));

    public void Clear()
    {
        Profile = null;
        Avatar = null;
        Bio = string.Empty;
        IsBusy = false;
        ErrorMessage = null;
        StatusMessage = null;
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        Clear();
        _limits = await capabilities.GetAsync(cancellationToken).ConfigureAwait(true);

        await RunAsync(async () =>
        {
            Profile = await publishers.GetOwnAsync(cancellationToken).ConfigureAwait(true);
            Bio = Profile.Bio;
            await LoadAvatarAsync(cancellationToken).ConfigureAwait(true);
        }).ConfigureAwait(true);

        OnPropertyChanged(nameof(LengthText));
    }

    [RelayCommand]
    private Task SaveAsync(CancellationToken cancellationToken) => !CanSave
        ? Task.CompletedTask
        : RunAsync(async () =>
        {
            Profile = await publishers
                .SetBioAsync(PublisherProfile.NormalizeBio(Bio), cancellationToken)
                .ConfigureAwait(true);
            Bio = Profile.Bio;
            StatusMessage = localization.Translate("Profile.Saved");
        });

    [RelayCommand]
    private async Task ChooseAvatarAsync(CancellationToken cancellationToken)
    {
        ErrorMessage = null;
        StatusMessage = null;

        PickedFile? picked = await files
            .PickAsync(
                localization.Translate("Publish.ChooseImage"),
                ImageFormats.PickerExtensions,
                cancellationToken)
            .ConfigureAwait(true);

        if (picked is null)
        {
            return;
        }

        if (MediaUploadRules.RejectAvatar(picked.Content, _limits.Media) is { } rejection)
        {
            ErrorMessage = localization.Translate(
                "Publish.Media." + rejection.Reason,
                ByteSize.Format(rejection.Limit, CultureInfo.CurrentCulture));
            return;
        }

        await RunAsync(async () =>
        {
            // The text being written is not saved by this and must not be lost by it either.
            Profile = await publishers
                .SetAvatarAsync(picked.Content, cancellationToken)
                .ConfigureAwait(true);
            StatusMessage = localization.Translate("Profile.Saved");
            await LoadAvatarAsync(cancellationToken).ConfigureAwait(true);
            AvatarChanged?.Invoke(this, Avatar);
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task RemoveAvatarAsync(CancellationToken cancellationToken) => Profile is null
        ? Task.CompletedTask
        : RunAsync(async () =>
        {
            await publishers.RemoveAvatarAsync(cancellationToken).ConfigureAwait(true);
            Profile = Profile with { AvatarUrl = string.Empty };
            Avatar = null;
            AvatarChanged?.Invoke(this, null);
            StatusMessage = localization.Translate("Profile.Saved");
        });

    [RelayCommand]
    private void OpenPublicPage()
    {
        if (Profile is { } profile && IsPublic)
        {
            PublicPageRequested?.Invoke(this, profile.Id);
        }
    }

    private async Task LoadAvatarAsync(CancellationToken cancellationToken) =>
        Avatar = await images
            .GetAsync(Profile?.AvatarUrl, cancellationToken)
            .ConfigureAwait(true);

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
