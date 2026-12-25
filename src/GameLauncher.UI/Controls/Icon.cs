using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace GameLauncher.UI.Controls;

public enum IconKind
{
    Library,
    Explore,
    Publishers,
    Upload,
    Download,
    Settings,
    Search,
    Folder,
    Check,
    More,
    Back,
    Close,
    Play,
    Plus,
    Copy,
    Sort,
    Hash,
    Left,
    Right,
    Chevron,
    Trash,
    Refresh,
    SignOut,
    SignIn,
    User,
    Pause,
    SkipBack,
    SkipForward,
    Volume,
    Mute,
    Star,
    Tag,
    Key,
}

/// <summary>
/// One line drawing on a 24 by 24 grid, in the colour of the text around it. Drawn rather than
/// shipped as pictures, so it is sharp at any size and follows the theme by itself.
/// </summary>
public sealed class Icon : Control
{
    private const double Grid = 24;

    public static readonly StyledProperty<IconKind> KindProperty =
        AvaloniaProperty.Register<Icon, IconKind>(nameof(Kind));

    public static readonly StyledProperty<double> SizeProperty =
        AvaloniaProperty.Register<Icon, double>(nameof(Size), 20);

    public static readonly StyledProperty<double> ThicknessProperty =
        AvaloniaProperty.Register<Icon, double>(nameof(Thickness), 2);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<Icon>();

    private static readonly Dictionary<IconKind, Geometry> Drawings = [];

    static Icon()
    {
        AffectsRender<Icon>(KindProperty, SizeProperty, ThicknessProperty, ForegroundProperty);
        AffectsMeasure<Icon>(SizeProperty);
    }

    public IconKind Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>The side of the square it is drawn in.</summary>
    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public double Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        double scale = Size / Grid;
        Matrix placed = Matrix.CreateScale(scale, scale)
            * Matrix.CreateTranslation((Bounds.Width - Size) / 2, (Bounds.Height - Size) / 2);

        using (context.PushTransform(placed))
        {
            Geometry drawing = DrawingOf(Kind);
            if (Kind == IconKind.Play)
            {
                context.DrawGeometry(Foreground, null, drawing);
                return;
            }

            Pen pen = new(Foreground, Thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            context.DrawGeometry(null, pen, drawing);
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    private static Geometry DrawingOf(IconKind kind)
    {
        if (!Drawings.TryGetValue(kind, out Geometry? drawing))
        {
            drawing = StreamGeometry.Parse(PathOf(kind));
            Drawings[kind] = drawing;
        }

        return drawing;
    }

    private static string PathOf(IconKind kind) => kind switch
    {
        IconKind.Library => "M4 4 V20 M9 4 V20 M14 5 L19 20",
        IconKind.Explore =>
            "M3 12 A9 9 0 1 0 21 12 A9 9 0 1 0 3 12 M15.5 8.5 L13.5 13.5 L8.5 15.5 L10.5 10.5 Z",
        IconKind.Publishers =>
            "M9 11 A3.5 3.5 0 1 0 9 4 A3.5 3.5 0 0 0 9 11 M2.5 20 C3.1 16 5.5 14 9 14 "
            + "C12.5 14 14.9 16 15.5 20 M16 4.5 A3.5 3.5 0 0 1 16 11 M18 14.5 C20 15.3 21.2 17.2 21.5 20",
        IconKind.Upload => "M12 16 V4 M7 9 L12 4 L17 9 M4 16 V20 H20 V16",
        IconKind.Download => "M12 4 V16 M7 11 L12 16 L17 11 M4 20 H20",
        IconKind.Settings => "M4 7 H14 M18 7 H20 M4 17 H6 M10 17 H20 M16 5 V9 M8 15 V19",
        IconKind.Search => "M4 11 A7 7 0 1 0 18 11 A7 7 0 1 0 4 11 M16 16 L21 21",
        IconKind.Folder => "M3 6 H9 L11 8 H21 V19 H3 Z",
        IconKind.Check => "M5 12 L10 17 L20 7",
        IconKind.More => "M5 12 H5.01 M12 12 H12.01 M19 12 H19.01",
        IconKind.Back => "M15 5 L8 12 L15 19",
        IconKind.Close => "M6 6 L18 18 M18 6 L6 18",
        IconKind.Pause => "M8 5 V19 M16 5 V19",
        IconKind.SkipBack => "M11 6 L5 12 L11 18 M19 6 L13 12 L19 18",
        IconKind.SkipForward => "M5 6 L11 12 L5 18 M13 6 L19 12 L13 18",
        IconKind.Volume => "M3 9.5 H7 L12 5 V19 L7 14.5 H3 Z M15.5 9 A4.5 4.5 0 0 1 15.5 15 M18 6.5 A8 8 0 0 1 18 17.5",
        IconKind.Mute => "M3 9.5 H7 L12 5 V19 L7 14.5 H3 Z M16 9.5 L21 14.5 M21 9.5 L16 14.5",
        IconKind.Star => "M12 3.5 L14.6 9 L20.5 9.8 L16.2 13.9 L17.3 19.8 L12 17 L6.7 19.8 L7.8 13.9 L3.5 9.8 L9.4 9 Z",
        IconKind.Tag => "M3 12 V4 H11 L21 14 L14 21 Z M7.5 8 H7.51",
        IconKind.Key => "M4 15.5 A4.5 4.5 0 1 0 13 15.5 A4.5 4.5 0 1 0 4 15.5 M11.7 12.3 L20 4 M16.5 7.5 L19.5 10.5",
        IconKind.Play => "M6 3.5 V20.5 L21 12 Z",
        IconKind.Plus => "M12 5 V19 M5 12 H19",
        IconKind.Copy => "M9 9 H20 V20 H9 Z M5 15 H4 V4 H15 V5",
        IconKind.Sort => "M7 5 V19 M3 15 L7 19 L11 15 M13 7 H21 M13 12 H19 M13 17 H17",
        IconKind.Hash => "M9.5 4 L7.5 20 M16.5 4 L14.5 20 M4 9 H20.5 M3.5 15 H20",
        IconKind.Left => "M14 6 L8 12 L14 18",
        IconKind.Right => "M10 6 L16 12 L10 18",
        IconKind.Chevron => "M6 9 L12 15 L18 9",
        IconKind.Trash => "M5 7 H19 M10 7 V4 H14 V7 M7 7 L8 20 H16 L17 7",
        IconKind.Refresh => "M20 12 A8 8 0 1 1 17.5 6.2 M18 2.5 V6.7 H13.8",
        IconKind.SignOut => "M10 4 H4 V20 H10 M15 8 L19 12 L15 16 M19 12 H9",
        IconKind.SignIn => "M14 4 H20 V20 H14 M11 8 L15 12 L11 16 M15 12 H4",
        IconKind.User => "M8 8 A4 4 0 1 0 16 8 A4 4 0 1 0 8 8 M4 20.5 C4.8 16.5 7.8 15 12 15 C16.2 15 19.2 16.5 20 20.5",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
