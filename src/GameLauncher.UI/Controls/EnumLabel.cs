using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using GameLauncher.UI.Localization;

namespace GameLauncher.UI.Controls;

/// <summary>
/// A value of the server's vocabulary in the user's language: <c>Visibility.Draft</c>,
/// <c>Stage.Beta</c>. It binds to the resource rather than reading it, so it follows a change of
/// language as every other label does.
/// </summary>
public sealed class EnumLabel : TextBlock
{
    public static readonly StyledProperty<string> GroupProperty =
        AvaloniaProperty.Register<EnumLabel, string>(nameof(Group), string.Empty);

    public static readonly StyledProperty<object?> ValueProperty =
        AvaloniaProperty.Register<EnumLabel, object?>(nameof(Value));

    private BindingExpressionBase? _binding;

    /// <summary>The first half of the key.</summary>
    public string Group
    {
        get => GetValue(GroupProperty);
        set => SetValue(GroupProperty, value);
    }

    public object? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property != GroupProperty && change.Property != ValueProperty)
        {
            return;
        }

        _binding?.Dispose();
        _binding = null;

        string? name = Value switch
        {
            Enum value => value.ToString(),
            // A setting that is kept as text: "dark" for Settings.Theme.Dark.
            string { Length: > 0 } text => char.ToUpperInvariant(text[0]) + text[1..],
            _ => null,
        };

        if (name is not null && Group.Length > 0)
        {
            _binding = Bind(TextProperty, TrExtension.BindingTo($"{Group}.{name}"));
        }
    }
}
