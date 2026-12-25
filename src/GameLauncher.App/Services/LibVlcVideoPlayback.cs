using GameLauncher.UI.Services;
using LibVLCSharp.Shared;
using Microsoft.Extensions.Logging;

namespace GameLauncher.App.Services;

/// <summary>
/// The LibVLC implementation. The first native dependency this repository has, which is why two
/// of its properties are about not being there.
///
/// <para>
/// Initialisation is <b>lazy and forgiving</b>: <c>Core.Initialize()</c> throws where the native
/// library is missing, and that is a machine without VLC rather than a bug — so it is caught,
/// logged once, and turned into <see cref="IsAvailable"/> being false. Doing it lazily also
/// keeps a ~100 MB native library out of start-up for the majority of sessions that never open a
/// game page with a trailer on it.
/// </para>
/// </summary>
public sealed class LibVlcVideoPlayback(ILogger<LibVlcVideoPlayback> logger) : IVideoPlayback
{
    private LibVLC? _libVlc;
    private MediaPlayer? _player;
    private bool _initialised;
    private bool _disposed;
    private int _volume = 80;

    public event EventHandler? Changed;

    public bool IsPaused => _player?.State == VLCState.Paused;

    public bool HasEnded => _player?.State == VLCState.Ended;

    public TimeSpan Position => TimeSpan.FromMilliseconds(Math.Max(0, _player?.Time ?? 0));

    public TimeSpan Duration => TimeSpan.FromMilliseconds(Math.Max(0, _player?.Length ?? 0));

    public int Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 100);

            // VLC forgets a volume set before there is any sound, so whoever listens to Changed
            // sets it again once there is.
            if (_player is { } player && player.Volume != _volume)
            {
                player.Volume = _volume;
            }
        }
    }

    public bool IsAvailable
    {
        get
        {
            Initialise();
            return _player is not null;
        }
    }

    public object? Player
    {
        get
        {
            Initialise();
            return _player;
        }
    }

    public bool Play(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !IsAvailable || _libVlc is null || _player is null)
        {
            return false;
        }

        try
        {
            // The URL is the server's own public media URL, http(s) and unsigned (D35). VLC
            // fetches it itself rather than the launcher downloading it first, which is what
            // makes seeking a Range request instead of a wait for the whole file.
            using Media media = new(_libVlc, new Uri(url));
            return _player.Play(media);
        }
        catch (Exception exception) when (exception is UriFormatException or VLCException)
        {
            logger.LogDebug(exception, "Could not play {Url}", url);
            return false;
        }
    }

    public void SetPaused(bool paused) => _player?.SetPause(paused);

    public void Seek(TimeSpan position)
    {
        if (_player is { IsSeekable: true } player)
        {
            player.Time = (long)position.TotalMilliseconds;
        }
    }

    /// <summary>
    /// Asked of the state and not of <c>IsPlaying</c>, which is false while a video is loading: one
    /// stopped too early went on to play over the next page.
    /// </summary>
    public void StopPlayback()
    {
        if (_player is { State: not (VLCState.NothingSpecial or VLCState.Stopped) } player)
        {
            player.Stop();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _player?.Dispose();
        _libVlc?.Dispose();
        _player = null;
        _libVlc = null;
    }

    /// <summary>
    /// On a thread of VLC's own, from which VLC must not be called: whoever listens moves to
    /// theirs before doing anything.
    /// </summary>
    private void OnChanged(object? sender, EventArgs args) => Changed?.Invoke(this, EventArgs.Empty);

    private void Initialise()
    {
        if (_initialised || _disposed)
        {
            return;
        }

        _initialised = true;

        try
        {
            LibVLCSharp.Shared.Core.Initialize();
            _libVlc = new LibVLC();
            _player = new MediaPlayer(_libVlc);
            _player.Playing += OnChanged;
            _player.Paused += OnChanged;
            _player.EndReached += OnChanged;
            _player.TimeChanged += OnChanged;
            _player.LengthChanged += OnChanged;
        }
        catch (Exception exception)
        {
            // Deliberately broad. What comes back from a missing native library depends on the
            // platform — a DllNotFoundException here, a TypeInitializationException there, a
            // VLCException where the library is present and unusable — and every one of them
            // means the same thing to this launcher: no playback on this machine.
            logger.LogInformation(
                exception, "Video playback is unavailable: LibVLC could not be initialised");
            _libVlc = null;
            _player = null;
        }
    }
}
