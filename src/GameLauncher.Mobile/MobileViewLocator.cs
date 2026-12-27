using GameLauncher.Mobile.Views;
using GameLauncher.UI;
using GameLauncher.UI.ViewModels;

namespace GameLauncher.Mobile;

/// <summary>The phone's pages. There is none for publishing, by design.</summary>
public sealed class MobileViewLocator : ViewLocator
{
    public MobileViewLocator()
    {
        Map<LoginViewModel, Login>();
        Map<ExploreViewModel, Explore>();
        Map<PublishersViewModel, Publishers>();
        Map<PublisherPageViewModel, PublisherPage>();
        Map<LibraryViewModel, Library>();
        Map<GameDetailViewModel, GameDetail>();
        Map<SettingsViewModel, Settings>();
        Map<ChangePasswordViewModel, ChangePassword>();
        Map<LegalViewModel, Legal>();
    }
}
