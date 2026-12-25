namespace GameLauncher.UI.Services;

/// <summary>
/// Plays one video at a time, inside the launcher. Behind an interface for the reason
/// <see cref="IImageProvider"/> is: what is underneath needs a native library loaded and a window
/// to draw into, and a view model that could not be constructed without those is a view model
/// nobody tests. Whether a picture appears is checked by hand in the window.
/// </summary>
public interface IVideoPlayback : IDisposable
{
    /// <summary>
    /// The video started, paused, moved on or ended. Raised on whatever thread the player uses.
    /// </summary>
    event EventHandler? Changed;

    /// <summary>
    /// Whether this machine can play anything at all. False is an ordinary outcome and not an
    /// error: on Linux playback depends on the VLC the distribution installed.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>What the view shows. Untyped so that nothing above the view names a native type.</summary>
    object? Player { get; }

    bool IsPaused { get; }

    /// <summary>It played to the end. False again as soon as something else is played.</summary>
    bool HasEnded { get; }

    TimeSpan Position { get; }

    /// <summary>Zero until the file has said.</summary>
    TimeSpan Duration { get; }

    /// <summary>From 0 to 100, kept from one video to the next.</summary>
    int Volume { get; set; }

    /// <summary>Starts <paramref name="url"/>, replacing whatever was playing.</summary>
    /// <returns>False when nothing could be started, so a caller can say so.</returns>
    bool Play(string url);

    void SetPaused(bool paused);

    void Seek(TimeSpan position);

    /// <summary>
    /// Stops, whether it is playing, paused or still loading. Safe when there is nothing to stop.
    /// Not called <c>Stop</c> because the analyzer refuses a reserved word (CA1716).
    /// </summary>
    void StopPlayback();
}
