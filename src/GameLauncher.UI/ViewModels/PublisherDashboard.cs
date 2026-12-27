using Avalonia.Media.Imaging;

namespace GameLauncher.UI.ViewModels;

/// <summary>
/// The page a publisher works from, as much of it as the shell needs. The page itself belongs to
/// the desktop: publishing takes a folder of files and a keyboard, and a head without it, such as
/// the phone, hands the shell none and gets no tab.
/// </summary>
public abstract class PublisherDashboard : ViewModelBase, IAccountScopedPage
{
    /// <summary>A game's own page was asked for, by id or slug.</summary>
    public abstract event EventHandler<string>? GameSelected;

    /// <summary>The publisher's own public page was asked for, by id.</summary>
    public abstract event EventHandler<string>? PublicPageRequested;

    /// <summary>The publisher's own picture was changed, or taken away and is null.</summary>
    public abstract event EventHandler<Bitmap?>? OwnAvatarChanged;

    public abstract Task LoadAsync(CancellationToken cancellationToken);

    public abstract void ResetForAccountChange();
}
