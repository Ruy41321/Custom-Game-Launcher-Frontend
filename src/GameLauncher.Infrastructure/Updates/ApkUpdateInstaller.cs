using GameLauncher.Core.Android;
using GameLauncher.Core.Updates;

namespace GameLauncher.Infrastructure.Updates;

/// <summary>
/// Installs a newer launcher over this one. The caller has already verified the download against
/// the signed release document; Android then checks the APK's own signature, replaces this
/// application and closes it.
/// </summary>
public sealed class ApkUpdateInstaller(
    IDevicePackages packages, IApkInspector inspector, string ownPackageName) : IUpdateInstaller
{
    public async Task<int> StartAsync(
        ReleaseDocument release,
        string archivePath,
        CancellationToken cancellationToken = default)
    {
        ApkInfo apk = await inspector.InspectAsync(archivePath, cancellationToken)
            .ConfigureAwait(false);

        // A release of a rebranded launcher would install beside this one and update nothing.
        if (apk.Package.PackageName != ownPackageName)
        {
            throw new PackageInstallException(
                PackageInstallFailure.WrongPackage,
                $"The release is {apk.Package.PackageName}, and this launcher is {ownPackageName}.");
        }

        await packages.InstallAsync(archivePath, ownPackageName, cancellationToken)
            .ConfigureAwait(false);
        return 0;
    }
}
