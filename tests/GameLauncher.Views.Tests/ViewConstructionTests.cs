using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using GameLauncher.App;
using GameLauncher.App.ViewModels;
using GameLauncher.App.Views;
using GameLauncher.Core.Localization;
using GameLauncher.UI.Localization;
using GameLauncher.UI.ViewModels;

namespace GameLauncher.Views.Tests;

/// <summary>
/// One question, asked of every page: does it build at all?
///
/// It exists because the answer was no. <c>Settings.axaml</c> passed a <c>{loc:Tr}</c> — which
/// is a binding, not a string (D3) — as a <c>StringFormat</c>, so constructing the page threw
/// an <see cref="InvalidCastException"/>, the shell's <c>ContentControl</c> swallowed it, and
/// the whole page rendered as an empty rectangle. Nothing failed: the launcher ran, the suite
/// was green, and every setting on that page was simply invisible until somebody looked at the
/// window. This is the cheapest test that would have said so.
/// </summary>
public sealed class ViewConstructionTests
{
    public static TheoryData<Type> EveryView() =>
    [
        typeof(Login),
        typeof(Explore),
        typeof(Publishers),
        typeof(PublisherPage),
        typeof(Library),
        typeof(GameDetail),
        typeof(Developer),
        typeof(ProductBuilds),
        typeof(ProductDetails),
        typeof(ProductArtwork),
        typeof(ProductDevlog),
        typeof(PublisherProfile),
        typeof(Settings),
        typeof(ChangePassword),
        typeof(Legal),
        typeof(MainWindow),
    ];

    [Theory]
    [MemberData(nameof(EveryView))]
    public void EveryViewCanBeBuilt(Type view)
    {
        AvaloniaFixture.Run(() =>
            Assert.IsAssignableFrom<Control>(Activator.CreateInstance(view)));
    }

    /// <summary>
    /// The locator names its pairs, so a page can be added to the shell and forgotten there. What
    /// a person would see is one line of text where the page should be.
    /// </summary>
    [Fact]
    public void EveryPageOfTheShellHasAView()
    {
        DesktopViewLocator locator = new();

        IEnumerable<Type> pages = typeof(MainWindowViewModel)
            .GetProperties()
            .Where(property => property.Name is not (
                nameof(MainWindowViewModel.CurrentPage) or nameof(MainWindowViewModel.Developer)))
            .Select(property => property.PropertyType)
            .Where(type => type.IsAssignableTo(typeof(ViewModelBase)))
            .Append(typeof(DeveloperViewModel));

        Assert.Empty(pages.Except(locator.Mapped));
    }
}

/// <summary>
/// Avalonia is process-wide and must be set up exactly once, before any UI type is touched.
/// The real <see cref="GameLauncher.App.App"/> is used rather than a stand-in, because the
/// styles a view resolves against are part of what is being tested.
/// </summary>
internal static class AvaloniaFixture
{
    private static readonly Lock Gate = new();
    private static bool _started;

    /// <summary>
    /// On the thread Avalonia was started on, which the test runner's own threads are not: a
    /// binding made on another one is only applied when that thread gets to it.
    /// </summary>
    public static void Run(Action test)
    {
        lock (Gate)
        {
            if (!_started)
            {
                using ManualResetEventSlim ready = new();
                Thread thread = new(() =>
                {
                    Start();
                    ready.Set();
                    Dispatcher.UIThread.MainLoop(CancellationToken.None);
                })
                {
                    IsBackground = true,
                };
                thread.Start();
                ready.Wait();
                _started = true;
            }
        }

        Dispatcher.UIThread.Invoke(test);
    }

    private static void Start()
    {
        AppBuilder.Configure<GameLauncher.App.App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true })
            .SetupWithoutStarting();

        // `{loc:Tr}` reads the source the running app initialises at start-up (D3); without
        // it every localized property on every page would throw for a reason that has
        // nothing to do with the page.
        LocalizationSource.Initialize(new ResourceManagerLocalizationService("en"));
    }
}
