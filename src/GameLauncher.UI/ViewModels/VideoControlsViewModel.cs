using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLauncher.UI.Services;

namespace GameLauncher.UI.ViewModels;

/// <summary>
/// The bar under a video: pause, back and forward, where it is, how loud. What is playing and
/// whether anything is at all belongs to the page.
/// </summary>
public sealed partial class VideoControlsViewModel : ViewModelBase
{
    private const double SkipSeconds = 10;

    /// <summary>How far a report may be from where somebody just moved to and still be believed.</summary>
    private const double SeekTolerance = 2;

    /// <summary>After this many the video is where it says it is, wherever that is.</summary>
    private const int IgnoredReports = 6;

    private readonly IVideoPlayback _playback;

    private bool _isActive;
    private bool _isReporting;
    private double? _seekTarget;
    private int _ignored;

    [ObservableProperty]
    private bool _isPaused;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeText))]
    private double _position;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeText))]
    [NotifyPropertyChangedFor(nameof(CanSeek))]
    private double _duration;

    [ObservableProperty]
    private double _volume;

    [ObservableProperty]
    private bool _isMuted;

    public VideoControlsViewModel(IVideoPlayback playback)
    {
        _playback = playback;
        _volume = playback.Volume;
        _playback.Changed += (_, _) => OnUiThread(Refresh);
    }

    /// <summary>The video played to its end.</summary>
    public event EventHandler? Ended;

    /// <summary>Not until the file has said how long it is.</summary>
    public bool CanSeek => Duration > 0;

    public string TimeText => $"{Format(Position)} / {Format(Duration)}";

    /// <summary>Told by the page when a video starts, and when there is none any more.</summary>
    public void Reset(bool isActive)
    {
        _isActive = isActive;
        _seekTarget = null;
        Report(() =>
        {
            IsPaused = false;
            Position = 0;
            Duration = 0;
        });
        ApplyVolume();
    }

    public void TogglePause()
    {
        if (_isActive)
        {
            IsPaused = !IsPaused;
            _playback.SetPaused(IsPaused);
        }
    }

    [RelayCommand]
    private void SkipBack() => Skip(-SkipSeconds);

    [RelayCommand]
    private void SkipForward() => Skip(SkipSeconds);

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    private void Skip(double seconds)
    {
        if (_isActive && CanSeek)
        {
            // Short of the end, which is where a video stops being one that can be moved in.
            Position = Math.Clamp(Position + seconds, 0, Math.Max(0, Duration - 0.5));
        }
    }

    private void Refresh()
    {
        // Late reports of a video that was stopped arrive after it.
        if (!_isActive)
        {
            return;
        }

        if (_playback.HasEnded)
        {
            Ended?.Invoke(this, EventArgs.Empty);
            return;
        }

        ApplyVolume();
        Report(() =>
        {
            IsPaused = _playback.IsPaused;
            Duration = _playback.Duration.TotalSeconds;

            double position = _playback.Position.TotalSeconds;
            if (_seekTarget is { } target
                && Math.Abs(position - target) > SeekTolerance
                && ++_ignored < IgnoredReports)
            {
                // Where it was before being moved: following it would pull the thumb back.
                return;
            }

            _seekTarget = null;
            Position = position;
        });
    }

    private void Report(Action update)
    {
        _isReporting = true;
        try
        {
            update();
        }
        finally
        {
            _isReporting = false;
        }
    }

    partial void OnPositionChanged(double value)
    {
        if (_isReporting || !_isActive)
        {
            return;
        }

        _seekTarget = value;
        _ignored = 0;
        _playback.Seek(TimeSpan.FromSeconds(value));
    }

    partial void OnVolumeChanged(double value)
    {
        // Moving the slider is asking to hear something.
        IsMuted = value <= 0;
        ApplyVolume();
    }

    partial void OnIsMutedChanged(bool value) => ApplyVolume();

    private void ApplyVolume() => _playback.Volume = IsMuted ? 0 : (int)Math.Round(Volume);

    private static string Format(double seconds)
    {
        TimeSpan time = TimeSpan.FromSeconds(seconds);
        return time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
    }
}
