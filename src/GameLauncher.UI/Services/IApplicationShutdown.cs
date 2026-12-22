namespace GameLauncher.UI.Services;

/// <summary>
/// Closing the application, behind an interface for one reason: a view model that called
/// <c>IClassicDesktopStyleApplicationLifetime.Shutdown</c> directly would be a view model
/// that ends the test host when a test presses its button. The same budget D32 spends on the
/// file picker, spent on the one other thing a test must not really do.
/// </summary>
public interface IApplicationShutdown
{
    void Shutdown();
}
