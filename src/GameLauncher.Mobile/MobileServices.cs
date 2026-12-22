using GameLauncher.Core.Platform;
using GameLauncher.UI.Services;

namespace GameLauncher.Mobile;

/// <summary>Android decides where an application lives, so there is no folder to choose or show.</summary>
internal sealed class NoFolders : IFolderPicker, IFileBrowser
{
    public Task<string?> PickAsync(string title, CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(null);

    public bool Reveal(string directory) => false;
}

/// <summary>Android closes the launcher itself when it replaces it.</summary>
internal sealed class ClosedBySystem : IApplicationShutdown
{
    public void Shutdown()
    {
    }
}
