using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace GameLauncher.UI.Controls;

/// <summary>A button that copies one piece of text. The clipboard belongs to the window.</summary>
public sealed class CopyText : AvaloniaObject
{
    public static readonly AttachedProperty<string?> ValueProperty =
        AvaloniaProperty.RegisterAttached<CopyText, Button, string?>("Value");

    static CopyText() => ValueProperty.Changed.AddClassHandler<Button>((button, _) =>
    {
        button.Click -= Copy;
        button.Click += Copy;
    });

    public static string? GetValue(Button button) => button.GetValue(ValueProperty);

    public static void SetValue(Button button, string? value) => button.SetValue(ValueProperty, value);

    private static async void Copy(object? sender, RoutedEventArgs e)
    {
        if (sender is Button button && GetValue(button) is { Length: > 0 } text
            && TopLevel.GetTopLevel(button)?.Clipboard is { } clipboard)
        {
            try
            {
                await clipboard.SetTextAsync(text).ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is ExternalException or TimeoutException)
            {
                // Another program is holding the clipboard, or the session is locked. Nothing waits
                // for this method, so letting it out would close the launcher over a copy, and the
                // text is still on screen to be selected.
            }
        }
    }
}
