using Android.App;
using Android.Content;
using Android.Net;
using Android.OS;
using Android.Provider;
using GameLauncher.Core.Android;
using GameLauncher.Core.Models;
using GameLauncher.Core.Platform;

namespace GameLauncher.Droid.Platform;

internal sealed class PhonePlatform : IRuntimePlatform
{
    public GamePlatform Platform => GamePlatform.Android;

    public BuildArchitecture Architecture => BuildArchitecture.Arm64;
}

internal sealed class PhoneDiskSpace : IDiskSpaceProbe
{
    public long AvailableFreeBytes(string path)
    {
        string? existing = path;
        while (existing is not null && !Directory.Exists(existing))
        {
            existing = Path.GetDirectoryName(existing);
        }

        if (existing is null)
        {
            return long.MaxValue;
        }

        using StatFs volume = new(existing);
        return volume.AvailableBytes;
    }
}

internal sealed class DeviceNetwork : IDeviceNetwork
{
    public bool IsMetered =>
        (Application.Context.GetSystemService(Context.ConnectivityService) as ConnectivityManager)
        ?.IsActiveNetworkMetered ?? false;
}

internal sealed class InstallConsent : IInstallConsent
{
    public bool IsGranted => Application.Context.PackageManager!.CanRequestPackageInstalls();

    public void Request()
    {
        using Intent settings = new(
            Settings.ActionManageUnknownAppSources,
            global::Android.Net.Uri.Parse("package:" + Application.Context.PackageName));

        if (MainActivity.InFront is { } activity)
        {
            activity.StartActivity(settings);
        }
    }
}
