using Avalonia;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Discovery;
using GameLauncher.Core.Localization;
using GameLauncher.UI.Localization;
using GameLauncher.UI.Services;
using GameLauncher.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GameLauncher.UI;

/// <summary>What every head does on the way up, once it has built its services.</summary>
public static class LauncherStartup
{
    /// <summary>
    /// The player's pages and the shell around them. Singletons: the shell holds all of them for
    /// the life of the application, and a page that keeps its scroll position and search term
    /// when you come back to it is what a user expects.
    /// </summary>
    public static IServiceCollection AddPlayerPages(this IServiceCollection services)
    {
        // Decoded artwork is shared by every page: a cover seen in Explore is the same bitmap
        // the library and the detail page show.
        services.AddSingleton<IImageProvider, CachedImageProvider>();

        services.AddSingleton<LoginViewModel>();
        services.AddSingleton<ExploreViewModel>();
        services.AddSingleton<PublishersViewModel>();
        services.AddSingleton<PublisherPageViewModel>();
        services.AddSingleton<LibraryViewModel>();
        services.AddSingleton<GameDetailViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<ChangePasswordViewModel>();
        services.AddSingleton<LegalViewModel>();
        services.AddSingleton<MainWindowViewModel>();

        return services;
    }

    /// <summary>
    /// Theme and language, before the first view exists. The user's explicit choice wins over the
    /// shipped configuration, which in turn wins over the product default.
    /// </summary>
    public static LauncherConfiguration ApplyPreferences(
        Application application, IServiceProvider services)
    {
        LauncherConfiguration configuration = services.GetRequiredService<LauncherConfiguration>();

        UserSettings settings = services
            .GetRequiredService<IUserSettingsStore>()
            .LoadAsync().GetAwaiter().GetResult();

        new ApplicationThemeSwitcher(application)
            .Apply(settings.ThemeVariant ?? configuration.Theme.Variant);

        ILocalizationService localization = services.GetRequiredService<ILocalizationService>();

        string? preferred = settings.Language ?? configuration.Localization.DefaultLanguage;
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            localization.TrySetLanguage(preferred);
        }

        LocalizationSource.Initialize(localization);
        return configuration;
    }

    /// <summary>
    /// Refreshes the stored address of the API, in the background and silently.
    ///
    /// Nothing on screen depends on it: a launcher whose backend has moved uses the address it
    /// knew for this run and the new one from the next start onwards. Which is why every
    /// failure here is a log line — there is nothing a person could do about it, and the
    /// launcher they are looking at is working.
    /// </summary>
    public static async Task RefreshEndpointAsync(IServiceProvider services)
    {
        ILogger logger = services
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("GameLauncher.Endpoint");

        try
        {
            LauncherConfiguration configuration =
                services.GetRequiredService<LauncherConfiguration>();

            EndpointClaim? claim = await services
                .GetRequiredService<IEndpointResolver>()
                .RefreshAsync(configuration)
                .ConfigureAwait(false);

            if (claim is not null && !string.Equals(
                    claim.BaseUrl, configuration.ApiBaseUrl, StringComparison.OrdinalIgnoreCase))
            {
                logger.LogInformation(
                    "The service registry names a different API address ({BaseUrl}); it will be " +
                    "used from the next start.",
                    claim.BaseUrl);
            }
        }
        catch (Exception exception)
        {
            logger.LogDebug(
                exception, "Refreshing the API address from the service registry failed.");
        }
    }
}
