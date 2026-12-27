using CommunityToolkit.Mvvm.ComponentModel;
using GameLauncher.Core.Models;
using GameLauncher.UI.ViewModels;

namespace GameLauncher.App.ViewModels;

/// <summary>One of the publisher's own products, in the list beside the page that edits it.</summary>
public sealed partial class ProductCardViewModel(Game game) : GameCoverCardViewModel(game)
{
    [ObservableProperty]
    private bool _isSelected;

    public GameVisibility Visibility => Game.Visibility;

    public bool IsPublic => Game.Visibility == GameVisibility.Public;
}
