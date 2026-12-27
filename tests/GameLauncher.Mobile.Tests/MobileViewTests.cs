using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using GameLauncher.Core.Android;
using GameLauncher.Core.Authentication;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Localization;
using GameLauncher.Core.Platform;
using GameLauncher.Infrastructure.DependencyInjection;
using GameLauncher.Infrastructure.Platform;
using GameLauncher.Mobile.Views;
using GameLauncher.UI.Localization;
using GameLauncher.UI.Services;
using GameLauncher.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace GameLauncher.Mobile.Tests;

/// <summary>
/// Every page of the phone, built and laid out at a phone's width. A page that throws is an
/// empty rectangle and nothing else says so.
/// </summary>
public sealed class MobileViewTests
{
    public static TheoryData<Type> EveryView() =>
    [
        typeof(Login),
        typeof(Explore),
        typeof(Publishers),
        typeof(PublisherPage),
        typeof(Library),
        typeof(GameDetail),
        typeof(Settings),
        typeof(ChangePassword),
        typeof(Legal),
        typeof(MobileShell),
    ];

    [Theory]
    [MemberData(nameof(EveryView))]
    public void EveryViewCanBeBuilt(Type view)
    {
        AvaloniaFixture.EnsureStarted();

        Assert.IsAssignableFrom<Control>(Activator.CreateInstance(view));
    }

    [Fact]
    public void EveryPageOfTheShellHasAView()
    {
        IEnumerable<Type> pages = typeof(MainWindowViewModel)
            .GetProperties()
            .Where(property => property.Name is not (
                nameof(MainWindowViewModel.CurrentPage) or nameof(MainWindowViewModel.Developer)))
            .Select(property => property.PropertyType)
            .Where(type => type.IsAssignableTo(typeof(ViewModelBase)));

        Assert.Empty(pages.Except(new MobileViewLocator().Mapped));
    }

    // The composition the phone really runs, with only the device substituted.
    [Fact]
    public async Task TheWholeShellResolvesAndEveryPageIsLaidOut()
    {
        AvaloniaFixture.EnsureStarted();
        string directory = Directory.CreateTempSubdirectory("launcher-mobile-").FullName;
        ServiceCollection services = new();
        MobileApp.AddMobileLauncher(services);
        services.AddSingleton<IPathProvider>(new PathProvider(directory, directory));
        services.AddAndroidInstallation("dev.launcher.test");
        services.AddSingleton(Substitute.For<IDevicePackages>());
        services.AddSingleton(Substitute.For<IDeviceNetwork>());
        services.AddSingleton(Substitute.For<IInstallConsent>());
        services.AddSingleton(Substitute.For<IThemeSwitcher>());
        services.AddSingleton(Substitute.For<IVideoPlayback>());
        services.AddSingleton(Substitute.For<IRuntimePlatform>());
        services.AddSingleton(Substitute.For<IDiskSpaceProbe>());
        services.AddSingleton(Substitute.For<ITokenStore>());
        ILauncherConfigurationProvider configuration =
            Substitute.For<ILauncherConfigurationProvider>();
        configuration.LoadAsync(Arg.Any<CancellationToken>()).Returns(
            new LauncherConfiguration { ApiBaseUrl = "http://localhost:1/" });
        services.AddSingleton(configuration);
        await using ServiceProvider provider = services.BuildServiceProvider();

        MainWindowViewModel shell = provider.GetRequiredService<MainWindowViewModel>();
        Assert.Null(shell.Developer);

        MobileShell view = new() { DataContext = shell };
        Window window = new() { Width = 384, Height = 832, Content = view };
        window.Show();

        ViewModelBase[] pages =
        [
            shell.Login, shell.Library, shell.Explore, shell.Publishers, shell.PublisherPage,
            shell.GameDetail, shell.Settings, shell.ChangePassword, shell.Legal,
        ];
        foreach (ViewModelBase page in pages)
        {
            shell.CurrentPage = page;
            window.UpdateLayout();

            Assert.Contains(
                view.GetVisualDescendants().OfType<UserControl>(),
                control => ReferenceEquals(control.DataContext, page) && control.Bounds.Width > 300);
        }

        // Leaving Settings empties its language box, which used to empty the shell's choice too.
        Assert.NotNull(shell.SelectedLanguage);

        window.Close();
    }
}

internal static class AvaloniaFixture
{
    private static readonly Lock Gate = new();
    private static bool _started;

    public static void EnsureStarted()
    {
        lock (Gate)
        {
            if (_started)
            {
                return;
            }

            AppBuilder.Configure<MobileApp>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true })
                .SetupWithoutStarting();
            LocalizationSource.Initialize(new ResourceManagerLocalizationService("en"));

            _started = true;
        }
    }
}
