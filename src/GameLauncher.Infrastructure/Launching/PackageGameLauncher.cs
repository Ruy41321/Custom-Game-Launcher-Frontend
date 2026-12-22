using GameLauncher.Core.Android;
using GameLauncher.Core.Installs;
using GameLauncher.Core.Launching;

namespace GameLauncher.Infrastructure.Launching;

/// <summary>
/// Opens an installed application. Android does not tell one application whether another is
/// running, so nothing here is ever reported as running, and opening a game twice returns to it.
/// </summary>
public sealed class PackageGameLauncher(
    IInstallStore installs, IDevicePackages packages, TimeProvider time) : IGameLauncher
{
    public event EventHandler<GameExitedEventArgs>? GameExited
    {
        add { }
        remove { }
    }

    public IReadOnlyList<RunningGame> Running => [];

    public bool IsRunning(string gameId) => false;

    public async Task<RunningGame> LaunchAsync(
        string gameId, CancellationToken cancellationToken = default)
    {
        InstalledGame? install = await installs
            .FindAsync(gameId, cancellationToken).ConfigureAwait(false);

        if (install is null || packages.Find(install.Entrypoint) is null)
        {
            throw new GameLaunchException(
                LaunchFailure.NotInstalled, $"{gameId} is not installed on this phone.");
        }

        if (install.State != InstallState.Installed)
        {
            throw new GameLaunchException(
                LaunchFailure.NotPlayable, $"{gameId} was not completely installed.");
        }

        if (!packages.Launch(install.Entrypoint))
        {
            throw new GameLaunchException(
                LaunchFailure.StartFailed, $"{install.Entrypoint} has nothing to open.");
        }

        DateTimeOffset now = time.GetUtcNow();
        await installs.SaveAsync(install with { LastPlayedAt = now }, cancellationToken)
            .ConfigureAwait(false);

        return new RunningGame(gameId, 0, now);
    }
}
