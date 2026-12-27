using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace GameLauncher.UI.Controls;

/// <summary>A button that opens one address in the browser, which is reached through the window.</summary>
public sealed class OpenLink : AvaloniaObject
{
    public static readonly AttachedProperty<Uri?> UriProperty =
        AvaloniaProperty.RegisterAttached<OpenLink, Button, Uri?>("Uri");

    static OpenLink() => UriProperty.Changed.AddClassHandler<Button>((button, _) =>
    {
        button.Click -= Open;
        button.Click += Open;
    });

    public static Uri? GetUri(Button button) => button.GetValue(UriProperty);

    public static void SetUri(Button button, Uri? value) => button.SetValue(UriProperty, value);

    private static async void Open(object? sender, RoutedEventArgs e)
    {
        if (sender is Button button && GetUri(button) is { } uri
            && TopLevel.GetTopLevel(button)?.Launcher is { } launcher)
        {
            try
            {
                await launcher.LaunchUriAsync(uri).ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
                or InvalidOperationException or IOException)
            {
                // No browser could be started. Nothing waits for this method, so letting it out
                // would close the launcher, and the address is still in the button's tooltip.
            }
        }
    }
}
