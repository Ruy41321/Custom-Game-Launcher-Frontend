using Android.App;
using Android.Content.Res;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using GameLauncher.Core.Android;
using GameLauncher.Core.Authentication;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Downloads;
using GameLauncher.Core.Platform;
using GameLauncher.Droid.Platform;
using GameLauncher.Infrastructure.Configuration;
using GameLauncher.Infrastructure.DependencyInjection;
using GameLauncher.Infrastructure.Downloads;
using GameLauncher.Infrastructure.Logging;
using GameLauncher.Infrastructure.Platform;
using GameLauncher.Mobile;
using GameLauncher.UI.Services;
using Microsoft.Extensions.DependencyInjection;

namespace GameLauncher.Droid;

[Application]
public sealed class LauncherApplication(IntPtr handle, JniHandleOwnership ownership)
    : AvaloniaAndroidApplication<DroidApp>(handle, ownership)
{
    public static IPathProvider Paths { get; private set; } = new PathProvider(".", ".");

    public override void OnCreate()
    {
        string root = FilesDir!.AbsolutePath;
        Paths = new PathProvider(Path.Combine(root, "app"), Path.Combine(root, "data"));
        Paths.EnsureDirectoriesExist();

        // The configuration and the branding travel inside the APK, where nothing can open them by
        // path. Copied at every start, so an update never leaves the old ones behind.
        CopyAssets(Assets!, "launcher", Paths.ApplicationDirectory);

        LauncherLogging.Configure(Paths, verbose: false);
        LauncherLogging.InstallGlobalHandlers(Paths);

        base.OnCreate();
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder).WithInterFont();

    private static void CopyAssets(AssetManager assets, string source, string destination)
    {
        string[] children = assets.List(source) ?? [];
        if (children.Length == 0)
        {
            using Stream input = assets.Open(source);
            using FileStream output = File.Create(destination);
            input.CopyTo(output);
            return;
        }

        Directory.CreateDirectory(destination);
        foreach (string child in children)
        {
            CopyAssets(assets, $"{source}/{child}", Path.Combine(destination, child));
        }
    }
}

public sealed class DroidApp : MobileApp
{
    protected override void ConfigurePlatform(IServiceCollection services)
    {
        services.AddSingleton(LauncherApplication.Paths);
        services.AddSingleton<IRuntimePlatform, PhonePlatform>();
        services.AddSingleton<IDiskSpaceProbe, PhoneDiskSpace>();
        services.AddSingleton<ILauncherConfigurationProvider, LauncherConfigurationProvider>();
        services.AddSingleton<ITokenStore, KeystoreTokenStore>();
        services.AddSingleton<IVideoPlayback, PhoneVideoPlayback>();

        services.AddAndroidInstallation(global::Android.App.Application.Context.PackageName!);
        services.AddSingleton<IDevicePackages, DevicePackages>();
        services.AddSingleton<IDeviceNetwork, DeviceNetwork>();
        services.AddSingleton<IInstallConsent, InstallConsent>();

        services.AddSingleton<DownloadNotifications>();
        services.AddSingleton<IInstallationService>(provider => new NotifyingInstallationService(
            ActivatorUtilities.CreateInstance<ApkInstallationService>(provider),
            provider.GetRequiredService<DownloadNotifications>()));
    }
}
