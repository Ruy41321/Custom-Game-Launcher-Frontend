using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Platform;
using GameLauncher.Infrastructure.DependencyInjection;
using GameLauncher.Mobile.Views;
using GameLauncher.UI;
using GameLauncher.UI.Services;
using GameLauncher.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;

namespace GameLauncher.Mobile;

/// <summary>
/// The phone's composition root. The head derives from it and says what the device is in
/// <see cref="ConfigurePlatform"/>.
/// </summary>
public partial class MobileApp : Application
{
    private ServiceProvider? _services;
    private MainWindowViewModel? _shell;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Android builds the view again whenever it recreates the activity. The services and the
        // shell are made once and outlive it, with whatever is being downloaded.
        if (ApplicationLifetime is IActivityApplicationLifetime activity)
        {
            activity.MainViewFactory = CreateMainView;
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime single)
        {
            single.MainView = CreateMainView();
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The launcher is in front again.</summary>
    public void Resume()
    {
        if (_shell is { } shell)
        {
            Run(shell.ResumeAsync, "Refreshing after coming back failed.");
        }
    }

    /// <summary>The phone's Back. False means there is nowhere left to go inside the launcher.</summary>
    public bool HandleBack() => _shell?.HandleBack() ?? false;

    protected virtual void ConfigurePlatform(IServiceCollection services)
    {
    }

    public static IServiceCollection AddMobileLauncher(IServiceCollection services)
    {
        services.AddLogging(builder => builder.AddProvider(new SerilogLoggerProvider(Log.Logger)));
        services.AddPlayerInfrastructure();

        services.AddSingleton<IFolderPicker, NoFolders>();
        services.AddSingleton<IFileBrowser, NoFolders>();
        services.AddSingleton<IApplicationShutdown, ClosedBySystem>();
        services.AddPlayerPages();

        return services;
    }

    private MobileShell CreateMainView()
    {
        if (_shell is null)
        {
            Start();
        }

        return new MobileShell { DataContext = _shell };
    }

    private void Start()
    {
        ServiceCollection services = new();
        AddMobileLauncher(services);
        services.AddSingleton<IThemeSwitcher>(_ => new ApplicationThemeSwitcher(this));
        ConfigurePlatform(services);
        _services = services.BuildServiceProvider();

        LauncherConfiguration configuration = LauncherStartup.ApplyPreferences(this, _services);
        ApplyAccent(configuration.Theme.AccentColor);

        MainWindowViewModel shell = _services.GetRequiredService<MainWindowViewModel>();
        shell.Logo = LoadLogo(configuration.Branding.LogoPath);
        _shell = shell;

        Run(() => shell.InitializeAsync(), "Restoring the stored session failed.");
        _ = LauncherStartup.RefreshEndpointAsync(_services);
    }

    private static void Run(Func<Task> work, string failure) =>
        _ = Dispatcher.UIThread.InvokeAsync(async () =>
        {
            try
            {
                await work().ConfigureAwait(true);
            }
            catch (Exception exception)
            {
                Log.Error(exception, "{Failure}", failure);
            }
        });

    private void ApplyAccent(string configured)
    {
        if (Color.TryParse(configured, out Color accent))
        {
            Resources["SystemAccentColor"] = accent;

            // White on a light accent cannot be read, and the accent is whatever a fork chose.
            double luminance =
                ((0.299 * accent.R) + (0.587 * accent.G) + (0.114 * accent.B)) / 255;
            Resources["OnAccentBrush"] = new SolidColorBrush(
                luminance > 0.6 ? Color.Parse("#1B1B1B") : Colors.White);
        }
    }

    /// <summary>Every way this fails means no logo, as on the desktop.</summary>
    private Bitmap? LoadLogo(string? configuredPath)
    {
        string? path = BrandingPaths.Resolve(
            _services!.GetRequiredService<IPathProvider>().ApplicationDirectory, configuredPath);

        if (path is null || !File.Exists(path))
        {
            return null;
        }

        try
        {
            return new Bitmap(path);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "The branding asset at {Path} could not be read", path);
            return null;
        }
    }
}
