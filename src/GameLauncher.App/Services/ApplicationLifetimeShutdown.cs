using Avalonia.Controls.ApplicationLifetimes;
using GameLauncher.UI.Services;

namespace GameLauncher.App.Services;

/// <summary>
/// The real one. It resolves the lifetime at call time rather than holding it, like the pickers
/// beside it: the shell is built before the window exists.
/// </summary>
public sealed class ApplicationLifetimeShutdown(Avalonia.Application application)
    : IApplicationShutdown
{
    public void Shutdown()
    {
        if (application.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }
}
