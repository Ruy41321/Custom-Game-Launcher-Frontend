using Avalonia;
using Avalonia.Controls;

namespace GameLauncher.UI.Controls;

/// <summary>
/// As many equal columns as fit, sharing the whole width. A window that is made wider gets
/// bigger cards and then one more of them, never a gap at the end of the row.
/// </summary>
public sealed class CardGrid : Panel
{
    public static readonly StyledProperty<double> MinItemWidthProperty =
        AvaloniaProperty.Register<CardGrid, double>(nameof(MinItemWidth), 200);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<CardGrid, double>(nameof(Spacing), 20);

    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<CardGrid, double>(nameof(RowSpacing), 24);

    static CardGrid() =>
        AffectsMeasure<CardGrid>(MinItemWidthProperty, SpacingProperty, RowSpacingProperty);

    /// <summary>The narrowest a card may get before there is one column fewer.</summary>
    public double MinItemWidth
    {
        get => GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    public static int ColumnsFor(double width, double minimum, double spacing) =>
        double.IsInfinity(width) || minimum <= 0
            ? 1
            : Math.Max(1, (int)((width + spacing) / (minimum + spacing)));

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? MinItemWidth : availableSize.Width;
        (int columns, double item) = Layout(width);

        double height = 0;
        for (int first = 0; first < Children.Count; first += columns)
        {
            double row = 0;
            for (int at = first; at < Math.Min(first + columns, Children.Count); at++)
            {
                Children[at].Measure(new Size(item, double.PositiveInfinity));
                row = Math.Max(row, Children[at].DesiredSize.Height);
            }

            height += row + (first > 0 ? RowSpacing : 0);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        (int columns, double item) = Layout(finalSize.Width);

        double top = 0;
        for (int first = 0; first < Children.Count; first += columns)
        {
            int last = Math.Min(first + columns, Children.Count);
            double row = 0;
            for (int at = first; at < last; at++)
            {
                row = Math.Max(row, Children[at].DesiredSize.Height);
            }

            for (int at = first; at < last; at++)
            {
                Children[at].Arrange(new Rect((at - first) * (item + Spacing), top, item, row));
            }

            top += row + RowSpacing;
        }

        return finalSize;
    }

    private (int Columns, double Item) Layout(double width)
    {
        int columns = ColumnsFor(width, MinItemWidth, Spacing);
        return (columns, Math.Max(0, (width - (Spacing * (columns - 1))) / columns));
    }
}
