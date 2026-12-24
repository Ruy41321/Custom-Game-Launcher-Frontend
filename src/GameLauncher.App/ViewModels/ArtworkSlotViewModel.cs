using GameLauncher.Core.Models;
using GameLauncher.UI.ViewModels;

namespace GameLauncher.App.ViewModels;

/// <summary>The place of a cover, a banner or a logo, which is there before the picture is.</summary>
public sealed record ArtworkSlotViewModel(MediaKind Kind, MediaCardViewModel? Card)
{
    public bool IsFilled => Card is not null;
}
