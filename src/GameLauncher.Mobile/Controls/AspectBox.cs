using Avalonia;
using Avalonia.Controls;

namespace GameLauncher.Mobile.Controls;

/// <summary>
/// As wide as it is given and as tall as the ratio says. Covers keep their shape on a screen of
/// any width, and a grid does not move while they load.
/// </summary>
public sealed class AspectBox : Decorator
{
    public static readonly StyledProperty<double> RatioProperty =
        AvaloniaProperty.Register<AspectBox, double>(nameof(Ratio), 1);

    static AspectBox() => AffectsMeasure<AspectBox>(RatioProperty);

    /// <summary>Width divided by height.</summary>
    public double Ratio
    {
        get => GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        Size size = new(width, width / Ratio);
        Child?.Measure(size);
        return size;
    }
}
