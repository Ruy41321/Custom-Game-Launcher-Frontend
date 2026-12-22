using System.Text;

namespace GameLauncher.Core.Models;

/// <summary>Somebody who publishes here, as everybody may see them.</summary>
public sealed record PublisherProfile
{
    public string Id { get; init; } = string.Empty;

    public string DisplayName { get; init; } = string.Empty;

    public string Bio { get; init; } = string.Empty;

    /// <summary>Empty when there is no picture.</summary>
    public string AvatarUrl { get; init; } = string.Empty;

    /// <summary>Public products only, whoever is asking.</summary>
    public int GameCount { get; init; }

    public int OtherCount { get; init; }

    /// <summary>
    /// The description as the server stores it: trimmed, and with the one line ending it accepts.
    /// A text box on Windows inserts a carriage return, which the server refuses as a control
    /// character.
    /// </summary>
    public static string NormalizeBio(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

    /// <summary>
    /// Counted the way the server counts, so that an emoji is one character on both sides.
    /// </summary>
    public static int BioLength(string normalized) => normalized.EnumerateRunes().Count();
}
