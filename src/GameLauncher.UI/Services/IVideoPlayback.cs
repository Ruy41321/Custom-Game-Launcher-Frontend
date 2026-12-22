namespace GameLauncher.UI.Services;

/// <summary>
/// Plays one video at a time, inside the launcher. Behind an interface for the reason
/// <see cref="IImageProvider"/> is: what is underneath needs a **native** library loaded and a
/// window to draw into, and a view model that could not be constructed without those is a view
/// model nobody tests.
///
/// <para>
/// The interface is deliberately a state machine and nothing more — play this URL, stop, is it
/// available, did it fail. Whether a picture actually appears is the one thing no test here can
/// answer, so what is tested is everything around it and the picture is checked by hand in the
/// window.
/// </para>
///
/// <para>
/// <see cref="Player"/> is typed as <see cref="object"/> on purpose. The view binds it to
/// <c>VideoView.MediaPlayer</c>, but nothing above the view has any business naming a
/// LibVLCSharp type, and a substitute in a test has nothing to hand back if the property
/// demands one.
/// </para>
/// </summary>
public interface IVideoPlayback : IDisposable
{
    /// <summary>
    /// Whether this machine can play anything at all. <b>False is an ordinary outcome, not an
    /// error</b>: on Linux there is no NuGet package carrying libvlc, so playback depends on the
    /// VLC the distribution installed, and a launcher on a machine without it must show the rest
    /// of the page rather than refuse to draw it.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>The object a <c>VideoView</c> binds to. Null where nothing was initialised.</summary>
    object? Player { get; }

    /// <summary>Starts <paramref name="url"/>, replacing whatever was playing.</summary>
    /// <returns>False when nothing could be started, so a caller can say so.</returns>
    bool Play(string url);

    /// <summary>
    /// Stops. Safe to call when nothing is playing, which is most of the time.
    /// Not called <c>Stop</c> because that is a reserved word in some languages and the
    /// analyzer refuses it on an interface member (CA1716).
    /// </summary>
    void StopPlayback();
}
