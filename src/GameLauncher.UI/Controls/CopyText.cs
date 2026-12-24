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
            await clipboard.SetTextAsync(text).ConfigureAwait(true);
        }
    }
}
