namespace GameLauncher.UI.Services;

/// <summary>
/// Asks the user for a directory. Behind an interface so the publish view model can be
/// exercised without a window — a file dialog is the one thing in the flow that cannot be
/// driven from a test.
/// </summary>
public interface IFolderPicker
{
    /// <summary>Null when the user cancelled, which is not an error.</summary>
    Task<string?> PickAsync(string title, CancellationToken cancellationToken = default);
}
