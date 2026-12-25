using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GameLauncher.App.Services;
using GameLauncher.App.ViewModels;
using GameLauncher.App.Views;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Platform;
using GameLauncher.Infrastructure.DependencyInjection;
using GameLauncher.UI;
using GameLauncher.UI.Services;
using GameLauncher.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;

namespace GameLauncher.App;

public partial class App : Application
{
    private ServiceProvider? _services;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        _services = BuildServiceProvider();

        // Read once here, synchronously: the shell cannot be rendered before we know the app's
        // name, theme and language.
        LauncherConfiguration configuration = LauncherStartup.ApplyPreferences(this, _services);
        AccentPalette.Apply(this, configuration.Theme.AccentColor);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            MainWindowViewModel shell = _services.GetRequiredService<MainWindowViewModel>();

            // Before the window exists, so the logo is there on the first frame rather than
            // appearing a moment later.
            shell.Logo = LoadBitmap(configuration.Branding.LogoPath);

            MainWindow window = new() { DataContext = shell };
            ApplyWindowIcon(window, configuration.Branding.WindowIconPath);

            desktop.MainWindow = window;

            // Restoring the session is a round trip, so it happens after the window is up
            // rather than in front of it: a launcher that shows nothing until the server
            // answers looks broken on a slow connection.
            _ = Dispatcher.UIThread.InvokeAsync(async () =>
            {
                try
                {
                    await shell.InitializeAsync().ConfigureAwait(true);
                }
                catch (Exception exception)
                {
                    Log.Error(exception, "Restoring the stored session failed.");
                }
            });

            // And for the same reason: asking the registry where the API lives happens behind
            // the window, never in front of it. What it learns is used by the *next* start,
            // because every HTTP client bound its address while this one was being built.
            _ = LauncherStartup.RefreshEndpointAsync(_services);

            desktop.ShutdownRequested += (_, _) =>
            {
                _services?.Dispose();
                Log.CloseAndFlush();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private ServiceProvider BuildServiceProvider()
    {
        ServiceCollection services = new();

        services.AddLogging(builder => builder.AddProvider(new SerilogLoggerProvider(Log.Logger)));
        services.AddLauncherInfrastructure();

        // The picker resolves the window at call time rather than holding it: the shell is
        // built before the window exists.
        services.AddSingleton<IFolderPicker>(_ => new StorageProviderFolderPicker(this));
        services.AddSingleton<IFilePicker>(_ => new StorageProviderFilePicker(this));
        services.AddSingleton<IThemeSwitcher>(_ => new ApplicationThemeSwitcher(this));
        services.AddSingleton<IApplicationShutdown>(_ => new ApplicationLifetimeShutdown(this));

        // One player for the whole launcher, because one video plays at a time and the native
        // library behind it is not something to hold two copies of. It initialises lazily, so a
        // session that never opens a trailer never loads it.
        services.AddSingleton<IVideoPlayback, LibVlcVideoPlayback>();

        services.AddPlayerPages();
        services.AddSingleton<ProfileEditorViewModel>();
        services.AddSingleton<DeveloperTokensViewModel>();
        services.AddSingleton<GameEditorViewModel>();
        services.AddSingleton<GameMediaViewModel>();
        services.AddSingleton<GameDevlogViewModel>();
        services.AddSingleton<DeveloperViewModel>();
        services.AddSingleton<PublisherDashboard>(
            provider => provider.GetRequiredService<DeveloperViewModel>());

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// A branding asset, or null. Every failure is one: a path that does not resolve, a file
    /// that is not there, and bytes that are not a picture all mean the same thing to the
    /// person looking at the window, and DISTRIBUTING.md §3.3 already promises that anything
    /// missing is simply not shown. A launcher that refused to open because a logo was the
    /// wrong shape would be a worse answer to a fork's typo.
    /// </summary>
    private Bitmap? LoadBitmap(string? configuredPath)
    {
        if (_services is null)
        {
            return null;
        }

        string? path = BrandingPaths.Resolve(
            _services.GetRequiredService<IPathProvider>().ApplicationDirectory, configuredPath);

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
            _services.GetRequiredService<ILogger<App>>()
                .LogWarning(exception, "The branding asset at {Path} could not be read", path);
            return null;
        }
    }

    private void ApplyWindowIcon(Window window, string? configuredPath)
    {
        Bitmap? icon = LoadBitmap(configuredPath);

        if (icon is not null)
        {
            window.Icon = new WindowIcon(icon);
        }
    }
}
