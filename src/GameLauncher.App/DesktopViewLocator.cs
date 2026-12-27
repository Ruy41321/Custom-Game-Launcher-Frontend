using GameLauncher.App.ViewModels;
using GameLauncher.App.Views;
using GameLauncher.UI;
using GameLauncher.UI.ViewModels;

namespace GameLauncher.App;

/// <summary>The desktop's pages. A page missing here is a failing test, not a blank window.</summary>
public sealed class DesktopViewLocator : ViewLocator
{
    public DesktopViewLocator()
    {
        Map<LoginViewModel, Login>();
        Map<ExploreViewModel, Explore>();
        Map<PublishersViewModel, Publishers>();
        Map<PublisherPageViewModel, PublisherPage>();
        Map<LibraryViewModel, Library>();
        Map<GameDetailViewModel, GameDetail>();
        Map<DeveloperViewModel, Developer>();
        Map<SettingsViewModel, Settings>();
        Map<ChangePasswordViewModel, ChangePassword>();
        Map<LegalViewModel, Legal>();
    }
}
