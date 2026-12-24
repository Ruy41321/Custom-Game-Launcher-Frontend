using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace GameLauncher.UI.Controls;

/// <summary>
/// A game's picture, filling whatever it is given, or a backdrop of the game's own while there is
/// none. The backdrop is worked out from the title, so a game without artwork always looks the
/// same and two of them side by side do not look alike.
/// </summary>
public sealed class GameArt : Control
{
    public static readonly StyledProperty<IImage?> SourceProperty =
        AvaloniaProperty.Register<GameArt, IImage?>(nameof(Source));

    public static readonly StyledProperty<string?> SeedProperty =
        AvaloniaProperty.Register<GameArt, string?>(nameof(Seed));

    static GameArt()
    {
        AffectsRender<GameArt>(SourceProperty, SeedProperty);
        ClipToBoundsProperty.OverrideDefaultValue<GameArt>(true);
    }

    public IImage? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>The title, or anything else that is the game's and does not change.</summary>
    public string? Seed
    {
        get => GetValue(SeedProperty);
        set => SetValue(SeedProperty, value);
    }

    /// <summary>
    /// Not <see cref="string.GetHashCode()"/>, which is a different number on every start.
    /// </summary>
    public static uint NumberOf(string? seed)
    {
        uint number = 2166136261;
        foreach (char letter in seed ?? string.Empty)
        {
            number = (number ^ letter) * 16777619;
        }

        return number;
    }

    /// <summary>The part of a picture that fills the target without stretching it.</summary>
    public static Rect Crop(Size picture, Size target)
    {
        if (picture.Width <= 0 || picture.Height <= 0 || target.Width <= 0 || target.Height <= 0)
        {
            return default;
        }

        double scale = Math.Max(target.Width / picture.Width, target.Height / picture.Height);
        Size part = new(target.Width / scale, target.Height / scale);
        return new Rect(
            (picture.Width - part.Width) / 2, (picture.Height - part.Height) / 2,
            part.Width, part.Height);
    }

    public override void Render(DrawingContext context)
    {
        Rect area = new(Bounds.Size);
        if (area.Width <= 0 || area.Height <= 0)
        {
            return;
        }

        if (Source is { } picture)
        {
            using (context.PushRenderOptions(
                new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            {
                context.DrawImage(picture, Crop(picture.Size, area.Size), area);
            }

            return;
        }

        DrawBackdrop(context, area, NumberOf(Seed));
    }

    private static void DrawBackdrop(DrawingContext context, Rect area, uint number)
    {
        double hue = number % 360;
        LinearGradientBrush sky = new()
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.35, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(HsvColor.ToRgb(hue, 0.55, 0.42), 0),
                new GradientStop(HsvColor.ToRgb((hue + 35) % 360, 0.6, 0.2), 1),
            },
        };
        context.FillRectangle(sky, area);

        double side = Math.Max(area.Width, area.Height);
        double x = area.Width * (0.55 + (((number >> 9) % 30) / 100.0));
        double y = area.Height * (0.2 + (((number >> 14) % 40) / 100.0));
        Color light = HsvColor.ToRgb((hue + 20) % 360, 0.45, 0.85);

        for (int ring = 3; ring >= 1; ring--)
        {
            double radius = side * 0.13 * ring;
            context.DrawEllipse(
                new SolidColorBrush(light, 0.09 + (0.05 * (3 - ring))), null,
                new Point(x, y), radius, radius);
        }

        double rise = area.Height * (0.62 + (((number >> 19) % 16) / 100.0));
        StreamGeometry hill = new();
        using (StreamGeometryContext line = hill.Open())
        {
            line.BeginFigure(new Point(0, rise), isFilled: true);
            line.CubicBezierTo(
                new Point(area.Width * 0.3, rise - (area.Height * 0.22)),
                new Point(area.Width * 0.55, rise + (area.Height * 0.2)),
                new Point(area.Width, rise - (area.Height * 0.06)));
            line.LineTo(new Point(area.Width, area.Height));
            line.LineTo(new Point(0, area.Height));
            line.EndFigure(isClosed: true);
        }

        context.DrawGeometry(
            new SolidColorBrush(HsvColor.ToRgb((hue + 45) % 360, 0.6, 0.12), 0.75), null, hill);
    }
}
