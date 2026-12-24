using Avalonia;
using Avalonia.Media;

namespace GameLauncher.UI.Services;

/// <summary>
/// Everything worked out from the one colour a fork configures. The accent can be any colour, so
/// what is written on it, and the accent itself when it is the writing, have to be adjusted until
/// they can be read.
/// </summary>
public sealed record AccentPalette(Color Accent, Color OnAccent, Color OnDarkPage, Color OnLightPage)
{
    /// <summary>What WCAG asks of ordinary text.</summary>
    private const double ReadableContrast = 4.5;

    private static readonly Color DarkPage = Color.Parse("#0F0D0F");
    private static readonly Color LightPage = Color.Parse("#F6F3F4");

    public static AccentPalette From(Color accent)
    {
        Color ink = Mix(accent, Colors.Black, 0.9);
        Color onAccent = Contrast(ink, accent) >= Contrast(Colors.White, accent) ? ink : Colors.White;

        return new AccentPalette(
            accent, onAccent,
            Readable(accent, DarkPage, Colors.White),
            Readable(accent, LightPage, Colors.Black));
    }

    /// <summary>
    /// Fills in the application's resources. A value that is not a colour leaves the theme's own,
    /// as a missing logo leaves the name: a typo must not cost a fork its launcher.
    /// </summary>
    public static void Apply(Application application, string configured)
    {
        if (!Color.TryParse(configured, out Color accent))
        {
            return;
        }

        AccentPalette palette = From(accent);
        IDictionary<object, object?> resources = application.Resources;

        resources["SystemAccentColor"] = palette.Accent;
        resources["SystemAccentColorLight1"] = Mix(accent, Colors.White, 0.15);
        resources["SystemAccentColorLight2"] = Mix(accent, Colors.White, 0.3);
        resources["SystemAccentColorLight3"] = Mix(accent, Colors.White, 0.45);
        resources["SystemAccentColorDark1"] = Mix(accent, Colors.Black, 0.15);
        resources["SystemAccentColorDark2"] = Mix(accent, Colors.Black, 0.3);
        resources["SystemAccentColorDark3"] = Mix(accent, Colors.Black, 0.45);
        resources["OnAccentColor"] = palette.OnAccent;
        resources["AccentOnDarkPageColor"] = palette.OnDarkPage;
        resources["AccentOnLightPageColor"] = palette.OnLightPage;
    }

    public static double Contrast(Color one, Color other)
    {
        double first = Luminance(one);
        double second = Luminance(other);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static Color Readable(Color accent, Color page, Color towards)
    {
        Color candidate = accent;
        for (double part = 0.1; part < 1 && Contrast(candidate, page) < ReadableContrast; part += 0.1)
        {
            candidate = Mix(accent, towards, part);
        }

        return candidate;
    }

    private static Color Mix(Color from, Color to, double part) => Color.FromRgb(
        Channel(from.R, to.R, part), Channel(from.G, to.G, part), Channel(from.B, to.B, part));

    private static byte Channel(byte from, byte to, double part) =>
        (byte)Math.Round(from + ((to - from) * part));

    private static double Luminance(Color color) =>
        (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

    private static double Linear(byte channel)
    {
        double value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
