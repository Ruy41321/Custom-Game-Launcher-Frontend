using System.Collections.Concurrent;
using GameLauncher.Core.Android;
using GameLauncher.Core.Api;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Downloads;
using GameLauncher.Core.Installs;
using GameLauncher.Core.Models;
using GameLauncher.Core.Platform;
using Microsoft.Extensions.Logging;

namespace GameLauncher.Infrastructure.Downloads;

/// <summary>
/// Installs a game on a phone: downloads its APK, checks it is the application its publisher
/// declared, and hands it to Android, which owns the result.
///
/// The row records the package name as the entrypoint and no directory. Android can remove or
/// replace the application without this launcher, so <see cref="RecoverAsync"/> asks the phone
/// what is really there.
/// </summary>
public sealed class ApkInstallationService(
    IDownloadApi downloadApi,
    IBlobFetcher fetcher,
    IInstallStore installStore,
    IPathProvider paths,
    IDiskSpaceProbe diskSpace,
    IUserSettingsStore settings,
    IApkInspector inspector,
    IDevicePackages packages,
    IDeviceNetwork network,
    TimeProvider time,
    ILogger<ApkInstallationService> logger) : IInstallationService
{
    /// <summary>Asking the system on every buffer would be thousands of calls per download.</summary>
    private const long NetworkCheckBytes = 4 * 1024 * 1024;

    private readonly DownloadStaging _staging = new(paths, logger);

    /// <summary>Games being installed now. The confirmation screen sends this launcher to the
    /// background and back, and coming back runs a recovery.</summary>
    private readonly ConcurrentDictionary<string, byte> _active = new(StringComparer.Ordinal);

    public async Task<InstallResult> InstallAsync(
        InstallRequest request,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!_active.TryAdd(request.Game.Id, 0))
        {
            throw new PackageInstallException(
                PackageInstallFailure.Failed, "This game is already being installed.");
        }

        try
        {
            return await InstallCoreAsync(request, progress, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _active.TryRemove(request.Game.Id, out _);
        }
    }

    public Task<IntegrityReport> VerifyAsync(
        string gameId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Android verifies what it installed.");

    public async Task<UninstallResult> UninstallAsync(
        string gameId, CancellationToken cancellationToken = default)
    {
        InstalledGame? install = await installStore
            .FindAsync(gameId, cancellationToken).ConfigureAwait(false);

        if (install is null)
        {
            return new UninstallResult(gameId, 0);
        }

        if (packages.Find(install.Entrypoint) is not null)
        {
            await packages.UninstallAsync(install.Entrypoint, cancellationToken)
                .ConfigureAwait(false);
        }

        _staging.Discard(install.BuildId);
        await installStore.RemoveAsync(gameId, cancellationToken).ConfigureAwait(false);

        return new UninstallResult(gameId, install.SizeBytes);
    }

    public async Task<RecoveryReport> RecoverAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = time.GetUtcNow();
        int changed = 0;

        IReadOnlyList<InstalledGame> installs = await installStore
            .GetAllAsync(cancellationToken).ConfigureAwait(false);

        foreach (InstalledGame install in installs)
        {
            if (_active.ContainsKey(install.GameId))
            {
                continue;
            }

            if (packages.Find(install.Entrypoint) is null)
            {
                await installStore.RemoveAsync(install.GameId, cancellationToken)
                    .ConfigureAwait(false);
                changed++;
            }
            else if (install.State == InstallState.Applying)
            {
                // Closed while Android was installing. The application is there, and which build
                // of it is unknown; installing again finds out without downloading anything.
                await installStore.SaveAsync(
                    install with { State = InstallState.Broken, UpdatedAt = now },
                    cancellationToken).ConfigureAwait(false);
                changed++;
            }
        }

        return new RecoveryReport(changed, _staging.Sweep(now));
    }

    private async Task<InstallResult> InstallCoreAsync(
        InstallRequest request,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        AndroidPackage declared = request.Build.Android
            ?? throw new PackageInstallException(
                PackageInstallFailure.WrongPackage, "The build does not say which package it is.");

        InstalledGame? existing = await installStore
            .FindAsync(request.Game.Id, cancellationToken).ConfigureAwait(false);

        progress?.Report(new DownloadProgress { Phase = InstallPhase.Planning });

        if (AlreadyOnTheDevice(declared))
        {
            return await RecordAsync(request, declared, existing, 0, cancellationToken)
                .ConfigureAwait(false);
        }

        UserSettings preferences = await settings
            .LoadAsync(cancellationToken).ConfigureAwait(false);
        EnsureNetworkAllowed(preferences);

        // Always in full: the installed copy belongs to Android and cannot be patched.
        DownloadPlan plan = await downloadApi
            .GetPlanAsync(request.Build.Id, null, cancellationToken).ConfigureAwait(false);

        PlannedFile apk = plan.Files is [var only]
            ? only
            : throw new PackageInstallException(
                PackageInstallFailure.WrongPackage, "An Android build is one APK.");

        progress?.Report(new DownloadProgress
        {
            Phase = InstallPhase.CheckingSpace,
            TotalBytes = apk.Size,
            TotalFiles = 1,
        });
        EnsureThereIsRoom(apk);

        string staged = InstallPaths.StagedBlob(
            paths.DownloadStagingDirectory, request.Build.Id, apk.Sha256);
        await DownloadAsync(apk, staged, preferences, progress, cancellationToken)
            .ConfigureAwait(false);

        await EnsureItIsTheDeclaredPackageAsync(staged, declared, cancellationToken)
            .ConfigureAwait(false);

        progress?.Report(new DownloadProgress
        {
            Phase = InstallPhase.Applying,
            TransferredBytes = apk.Size,
            TotalBytes = apk.Size,
            TotalFiles = 1,
        });

        await installStore.SaveAsync(
            Row(request, declared, existing, InstallState.Applying), cancellationToken)
            .ConfigureAwait(false);

        try
        {
            await packages.InstallAsync(staged, declared.PackageName, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            // Android replaces an application completely or not at all, so what the row said
            // before is still true. The APK stays: trying again costs no download.
            await RestoreAsync(request.Game.Id, existing).ConfigureAwait(false);
            throw;
        }

        InstallResult result = await RecordAsync(
            request, declared, existing, apk.Size, CancellationToken.None).ConfigureAwait(false);

        _staging.Discard(request.Build.Id);
        progress?.Report(new DownloadProgress { Phase = InstallPhase.Done });
        return result;
    }

    /// <summary>True when there is nothing to do; throws when Android would certainly refuse.</summary>
    private bool AlreadyOnTheDevice(AndroidPackage declared)
    {
        if (declared.MinSdk > packages.SdkVersion)
        {
            throw new PackageInstallException(
                PackageInstallFailure.DeviceTooOld,
                $"The build needs API {declared.MinSdk} and this phone has {packages.SdkVersion}.");
        }

        if (packages.Find(declared.PackageName) is not { } present)
        {
            return false;
        }

        if (!Same(present.SignerSha256, declared.SignerSha256))
        {
            throw new PackageInstallException(
                PackageInstallFailure.SignatureConflict,
                $"{declared.PackageName} is installed with another signature.");
        }

        if (present.VersionCode > declared.VersionCode)
        {
            throw new PackageInstallException(
                PackageInstallFailure.Downgrade,
                $"{declared.PackageName} {present.VersionCode} is newer than {declared.VersionCode}.");
        }

        return present.VersionCode == declared.VersionCode;
    }

    private void EnsureNetworkAllowed(UserSettings preferences)
    {
        if (preferences.DownloadOnWifiOnly && network.IsMetered)
        {
            throw new PackageInstallException(
                PackageInstallFailure.MobileData, "Downloads are limited to Wi-Fi.");
        }
    }

    private void EnsureThereIsRoom(PlannedFile apk)
    {
        // The staged APK, Android's own copy of it, and what it unpacks.
        long needed = apk.Size * 3;
        long available = diskSpace.AvailableFreeBytes(paths.DownloadStagingDirectory);

        if (available < needed)
        {
            throw new InsufficientDiskSpaceException(
                paths.DownloadStagingDirectory, needed, available);
        }
    }

    private async Task DownloadAsync(
        PlannedFile apk,
        string staged,
        UserSettings preferences,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        long transferred = 0;
        long checkedAt = 0;
        bool leftWifi = false;

        using CancellationTokenSource transfer =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        void Report(long delta)
        {
            transferred += delta;

            if (preferences.DownloadOnWifiOnly && transferred - checkedAt >= NetworkCheckBytes)
            {
                checkedAt = transferred;
                if (network.IsMetered)
                {
                    leftWifi = true;
                    transfer.Cancel();
                }
            }

            progress?.Report(new DownloadProgress
            {
                Phase = InstallPhase.Downloading,
                TransferredBytes = transferred,
                TotalBytes = apk.Size,
                TotalFiles = 1,
            });
        }

        try
        {
            await fetcher.FetchAsync(apk, staged, new DirectProgress(Report), transfer.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            leftWifi && !cancellationToken.IsCancellationRequested)
        {
            EnsureNetworkAllowed(preferences);
            throw;
        }
    }

    /// <summary>
    /// The hash proves these are the bytes the publisher uploaded. This proves they are the
    /// application the publisher named, before a system screen asks the user to trust it.
    /// </summary>
    private async Task EnsureItIsTheDeclaredPackageAsync(
        string staged, AndroidPackage declared, CancellationToken cancellationToken)
    {
        AndroidPackage actual;
        try
        {
            actual = (await inspector.InspectAsync(staged, cancellationToken)
                .ConfigureAwait(false)).Package;
        }
        catch (ApkException exception)
        {
            throw new PackageInstallException(
                PackageInstallFailure.Incompatible, "The APK cannot be installed.", exception);
        }

        if (actual.PackageName != declared.PackageName
            || actual.VersionCode != declared.VersionCode
            || !Same(actual.SignerSha256, declared.SignerSha256))
        {
            throw new PackageInstallException(
                PackageInstallFailure.WrongPackage,
                $"The APK is {actual.PackageName} {actual.VersionCode}, "
                + $"declared as {declared.PackageName} {declared.VersionCode}.");
        }
    }

    private async Task<InstallResult> RecordAsync(
        InstallRequest request,
        AndroidPackage declared,
        InstalledGame? existing,
        long downloaded,
        CancellationToken cancellationToken)
    {
        InstalledGame installed = Row(request, declared, existing, InstallState.Installed);
        await installStore.SaveAsync(installed, cancellationToken).ConfigureAwait(false);

        logger.LogInformation(
            "Installed {Game} build {Build} as {Package}",
            request.Game.Slug, request.Build.Id, declared.PackageName);

        return new InstallResult
        {
            Install = installed,
            DownloadedBytes = downloaded,
            Kind = DownloadKind.Full,
            WasUpdate = existing is not null,
        };
    }

    private Task RestoreAsync(string gameId, InstalledGame? existing) => existing is null
        ? installStore.RemoveAsync(gameId, CancellationToken.None)
        : installStore.SaveAsync(existing, CancellationToken.None);

    private InstalledGame Row(
        InstallRequest request,
        AndroidPackage declared,
        InstalledGame? existing,
        InstallState state) => new()
        {
            GameId = request.Game.Id,
            GameSlug = request.Game.Slug,
            GameTitle = request.Game.Title,
            CoverUrl = request.Game.CoverUrl.Length > 0
                ? request.Game.CoverUrl
                : existing?.CoverUrl ?? string.Empty,
            BuildId = request.Build.Id,
            VersionId = request.Version.Id,
            VersionSemver = request.Version.Semver,
            Platform = request.Build.Platform,
            Architecture = request.Build.Architecture,
            Entrypoint = declared.PackageName,
            SizeBytes = request.Build.TotalSizeBytes,
            FileCount = 1,
            State = state,
            InstalledAt = existing?.InstalledAt ?? time.GetUtcNow(),
            UpdatedAt = time.GetUtcNow(),
            LastPlayedAt = existing?.LastPlayedAt,
        };

    private static bool Same(string one, string other) =>
        string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reports on the calling thread, so the bytes are counted in order.</summary>
    private sealed class DirectProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
