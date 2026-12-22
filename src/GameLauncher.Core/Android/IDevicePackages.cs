namespace GameLauncher.Core.Android;

/// <summary>An application as the phone reports it.</summary>
public sealed record DevicePackage(string PackageName, long VersionCode, string SignerSha256);

public enum PackageInstallFailure
{
    /// <summary>The phone runs an Android older than the build supports.</summary>
    DeviceTooOld,

    /// <summary>The same application is installed, signed by somebody else.</summary>
    SignatureConflict,

    /// <summary>The phone holds a newer version, which Android never replaces with an older one.</summary>
    Downgrade,

    /// <summary>The package is not the one its publisher declared.</summary>
    WrongPackage,

    /// <summary>Android will not run it on this phone.</summary>
    Incompatible,

    /// <summary>Android, a protection service or an administrator refused.</summary>
    Blocked,

    /// <summary>The user asked for Wi-Fi only, and there is none.</summary>
    MobileData,

    Failed,
}

public sealed class PackageInstallException(
    PackageInstallFailure reason, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public PackageInstallFailure Reason { get; } = reason;
}

/// <summary>
/// The phone's own installer. Installing and removing both end on a system screen the user
/// answers; declining is an <see cref="OperationCanceledException"/>, not a failure.
/// </summary>
public interface IDevicePackages
{
    /// <summary>The Android API level.</summary>
    int SdkVersion { get; }

    DevicePackage? Find(string packageName);

    Task InstallAsync(
        string apkPath, string packageName, CancellationToken cancellationToken = default);

    Task UninstallAsync(string packageName, CancellationToken cancellationToken = default);

    /// <summary>False when the application has nothing to open.</summary>
    bool Launch(string packageName);
}

/// <summary>
/// Whether this launcher may install applications. Android asks for it once, on a settings page
/// that says nothing about games, so the launcher explains it first.
/// </summary>
public interface IInstallConsent
{
    bool IsGranted { get; }

    /// <summary>Opens the system page. The answer is read when the user comes back.</summary>
    void Request();
}

/// <summary>A desktop needs nobody's permission to write a directory.</summary>
public sealed class InstallConsentNotNeeded : IInstallConsent
{
    public bool IsGranted => true;

    public void Request()
    {
    }
}

public interface IDeviceNetwork
{
    /// <summary>Mobile data, or a Wi-Fi network marked as limited.</summary>
    bool IsMetered { get; }
}
