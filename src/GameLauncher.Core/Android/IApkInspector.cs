namespace GameLauncher.Core.Android;

/// <summary>Opens an APK on this machine and reads it with <see cref="ApkReader"/>.</summary>
public interface IApkInspector
{
    /// <exception cref="ApkException">The file cannot be published, and why.</exception>
    Task<ApkInfo> InspectAsync(string path, CancellationToken cancellationToken = default);
}
