using CommunityToolkit.Mvvm.ComponentModel;
using GameLauncher.Core.Models;
using GameLauncher.UI.Services;
using GameLauncher.UI.ViewModels;

namespace GameLauncher.App.ViewModels;

/// <summary>
/// One row of the publisher's version list.
///
/// It exists because the row has to say two things <see cref="GameVersion"/> cannot carry.
/// Which builds hang off it: a version is a wire record that knows nothing about builds — the
/// server sends the two lists side by side — so joining them is the page's job, and a view
/// model is where that join can be read by a test instead of inferred from a template. And
/// whether it is published, as something that <em>changes</em>: publishing a version is now a
/// button on this row, and the row it changes must be able to say so without the list being
/// rebuilt underneath the publisher's cursor.
/// </summary>
public sealed partial class VersionRowViewModel : ObservableObject
{
    public VersionRowViewModel(GameVersion version, IEnumerable<GameBuild> builds)
    {
        _version = version;
        _builds = [.. builds];
    }

    [ObservableProperty]
    private GameVersion _version;

    /// <summary>The builds under this version, shown inside its card.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReadyBuild))]
    private IReadOnlyList<GameBuild> _builds;

    public string Id => Version.Id;

    public string Semver => Version.Semver;

    public BuildStage Stage => Version.Stage;

    public bool Published => Version.Published;

    /// <summary>Without one there is nothing to download, published or not.</summary>
    public bool HasReadyBuild => Builds.Any(build => build.Status == BuildStatus.Ready);

    partial void OnVersionChanged(GameVersion value)
    {
        OnPropertyChanged(nameof(Semver));
        OnPropertyChanged(nameof(Stage));
        OnPropertyChanged(nameof(Published));
    }
}
