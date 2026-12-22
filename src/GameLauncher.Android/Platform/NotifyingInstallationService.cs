using GameLauncher.Core.Downloads;
using GameLauncher.Core.Models;

namespace GameLauncher.Droid.Platform;

/// <summary>Keeps Android from stopping a download when the launcher leaves the screen.</summary>
internal sealed class NotifyingInstallationService(
    IInstallationService inner, DownloadNotifications notifications) : IInstallationService
{
    public async Task<InstallResult> InstallAsync(
        InstallRequest request,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        notifications.Begin(request.Game.Title);
        try
        {
            return await inner
                .InstallAsync(request, new Relay(progress, notifications), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            notifications.End(request.Build.Android?.PackageName);
        }
    }

    public Task<IntegrityReport> VerifyAsync(
        string gameId, CancellationToken cancellationToken = default) =>
        inner.VerifyAsync(gameId, cancellationToken);

    public Task<UninstallResult> UninstallAsync(
        string gameId, CancellationToken cancellationToken = default) =>
        inner.UninstallAsync(gameId, cancellationToken);

    public Task<RecoveryReport> RecoverAsync(CancellationToken cancellationToken = default) =>
        inner.RecoverAsync(cancellationToken);

    private sealed class Relay(
        IProgress<DownloadProgress>? next, DownloadNotifications notifications)
        : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value)
        {
            next?.Report(value);
            notifications.Report(value.TotalBytes > 0
                ? Math.Clamp((double)value.TransferredBytes / value.TotalBytes, 0, 1)
                : null);
        }
    }
}
