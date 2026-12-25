using GameLauncher.Core.Api;
using GameLauncher.Core.Authentication;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Diagnostics;
using GameLauncher.Core.Discovery;
using GameLauncher.Core.Downloads;
using GameLauncher.Core.Installs;
using GameLauncher.Core.Launching;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Media;
using GameLauncher.Core.Platform;
using GameLauncher.Core.Publishing;
using GameLauncher.Core.Updates;
using GameLauncher.Infrastructure.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace GameLauncher.Infrastructure.Tests.DependencyInjection;

/// <summary>
/// The composition root is the one place a wiring mistake goes unnoticed until the app is
/// started by hand. Resolving every service here turns that into a failing test instead.
/// </summary>
public sealed class ServiceCollectionExtensionsTests
{
    private static ServiceProvider BuildProvider()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddLauncherInfrastructure();
        return services.BuildServiceProvider(validateScopes: true);
    }

    [Theory]
    [InlineData(typeof(IPathProvider))]
    [InlineData(typeof(ILauncherConfigurationProvider))]
    [InlineData(typeof(LauncherConfiguration))]
    [InlineData(typeof(IUserSettingsStore))]
    [InlineData(typeof(ILocalizationService))]
    [InlineData(typeof(ITokenStore))]
    [InlineData(typeof(IAuthenticationService))]
    [InlineData(typeof(IAuthApi))]
    [InlineData(typeof(IAccountApi))]
    [InlineData(typeof(IAccountService))]
    [InlineData(typeof(ICatalogApi))]
    [InlineData(typeof(ICurationApi))]
    [InlineData(typeof(ILibraryApi))]
    [InlineData(typeof(IDownloadApi))]
    [InlineData(typeof(IInstallStore))]
    [InlineData(typeof(IBlobFetcher))]
    [InlineData(typeof(IDiskSpaceProbe))]
    [InlineData(typeof(IFileBrowser))]
    [InlineData(typeof(IInstallationService))]
    [InlineData(typeof(IGameLauncher))]
    [InlineData(typeof(IPublishingApi))]
    [InlineData(typeof(IBuildPackager))]
    [InlineData(typeof(IBuildPublisher))]
    [InlineData(typeof(IImageLoader))]
    [InlineData(typeof(ICapabilitiesApi))]
    [InlineData(typeof(ICrashReportApi))]
    [InlineData(typeof(ICrashReportUploader))]
    [InlineData(typeof(IServerCapabilityProvider))]
    [InlineData(typeof(IServerReachability))]
    [InlineData(typeof(IEndpointCache))]
    [InlineData(typeof(IServiceRegistryApi))]
    [InlineData(typeof(IEndpointResolver))]
    [InlineData(typeof(ILibraryCache))]
    [InlineData(typeof(ILauncherReleaseApi))]
    [InlineData(typeof(ILauncherUpdateDownloader))]
    [InlineData(typeof(IUpdateChecker))]
    [InlineData(typeof(IUpdateInstaller))]
    [InlineData(typeof(UpdateSettings))]
    public void EveryRegisteredServiceCanActuallyBeBuilt(Type serviceType)
    {
        using ServiceProvider provider = BuildProvider();

        Assert.NotNull(provider.GetRequiredService(serviceType));
    }

    // The auth client exists to break the cycle that would otherwise form: an authenticated
    // client needs a token, obtaining one is a call, and that call would need a token.
    [Fact]
    public void TheAuthenticatedClientsAndTheAuthClientCoexist()
    {
        using ServiceProvider provider = BuildProvider();

        Assert.NotNull(provider.GetRequiredService<IAuthApi>());
        Assert.NotNull(provider.GetRequiredService<ICatalogApi>());
    }

    /// <summary>
    /// The cycle erasure would have introduced if it had gone on <c>IAuthenticationService</c>:
    /// the account route runs on the authenticated client, whose handler needs the session
    /// service, so a session service that needed the account client back would make the graph
    /// unbuildable. Composing them in <c>AccountService</c> is what keeps this resolvable, and
    /// this asserts it rather than leaving it to a comment.
    /// </summary>
    [Fact]
    public void ErasureDoesNotMakeTheSessionServiceDependOnItsOwnTokenHandler()
    {
        using ServiceProvider provider = BuildProvider();

        Assert.NotNull(provider.GetRequiredService<IAccountService>());
        Assert.NotNull(provider.GetRequiredService<IAuthenticationService>());
    }

    /// <summary>
    /// The endpoint resolver sits in front of the configuration singleton, so a mistake in
    /// that order is a container that cannot build itself rather than a launcher that quietly
    /// keeps the shipped address. It also pins the shipped behaviour: with no registry
    /// configured, the effective endpoint is exactly what <c>launcher.config.json</c> says.
    /// </summary>
    [Fact]
    public async Task TheEffectiveEndpointIsTheShippedOneWithNoRegistryConfigured()
    {
        using ServiceProvider provider = BuildProvider();

        LauncherConfiguration configuration = provider.GetRequiredService<LauncherConfiguration>();
        LauncherConfiguration shipped = await provider
            .GetRequiredService<ILauncherConfigurationProvider>()
            .LoadAsync(TestContext.Current.CancellationToken);

        Assert.False(configuration.ServiceRegistry.IsConfigured);
        Assert.Equal(shipped.ApiBaseUrl, configuration.ApiBaseUrl);
    }

    /// <summary>
    /// The key is compiled in and the shipped repository carries none, so an unmodified build
    /// of this launcher checks for no updates at all — which is the correct state for a fork
    /// that has not set up signing, and the one a test should notice changing.
    /// </summary>
    [Fact]
    public void TheUpdateSettingsComeFromTheAssemblyTheConfigurationAndTheBinary()
    {
        using ServiceProvider provider = BuildProvider();

        UpdateSettings settings = provider.GetRequiredService<UpdateSettings>();

        Assert.Equal(ReleaseTargets.StableChannel, settings.Channel);
        Assert.Empty(settings.PublicKeyBase64);
        Assert.True(ReleaseVersion.TryParse(settings.CurrentVersion, out _));
    }

    [Fact]
    public void TheConfigurationIsReadOnceAndShared()
    {
        using ServiceProvider provider = BuildProvider();

        Assert.Same(
            provider.GetRequiredService<LauncherConfiguration>(),
            provider.GetRequiredService<LauncherConfiguration>());
    }

    /// <summary>
    /// Another head brings its own of these and nothing more. A service that quietly starts
    /// needing a desktop one shows up here rather than on a phone.
    /// </summary>
    [Fact]
    public void AHeadThatAnswersForItsPlatformGetsEverythingElse()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddPlayerInfrastructure();

        Type[] platform =
        [
            typeof(IPathProvider), typeof(IRuntimePlatform), typeof(IDiskSpaceProbe),
            typeof(IFileBrowser), typeof(ILauncherConfigurationProvider), typeof(ITokenStore),
            typeof(IInstallationService), typeof(IGameLauncher), typeof(IUpdateInstaller),
        ];

        foreach (Type service in platform)
        {
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == service);
            services.AddSingleton(service, Substitute.For([service], []));
        }

        Assert.DoesNotContain(
            services, descriptor => descriptor.ServiceType == typeof(IPublishingApi));

        // With a real configuration, since every client reads its address on the way up.
        services.AddSingleton(new LauncherConfiguration { ApiBaseUrl = "https://example.test" });

        using ServiceProvider provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.NotNull(provider.GetRequiredService<ILibraryApi>());
        Assert.NotNull(provider.GetRequiredService<IUpdateChecker>());
    }
}
