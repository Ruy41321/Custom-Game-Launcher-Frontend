using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Android.Views;
using Android.Widget;
using Avalonia.Android;
using Avalonia.Controls;
using Avalonia.Platform;
using GameLauncher.UI.Services;

namespace GameLauncher.Droid.Platform;

/// <summary>Android's own player inside the page. MP4 and WebM need nothing shipped with the app.</summary>
internal sealed class PhoneVideoPlayback : IVideoPlayback
{
    private VideoSurface? _surface;

    /// <summary>Never: the controls over the picture are Android's and answer for themselves.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public bool IsAvailable => true;

    public bool IsPaused => false;

    public bool HasEnded => false;

    public TimeSpan Position => TimeSpan.Zero;

    public TimeSpan Duration => TimeSpan.Zero;

    /// <summary>The phone's own keys set it.</summary>
    public int Volume { get; set; } = 100;

    public object? Player => _surface;

    public bool Play(string url)
    {
        StopPlayback();
        _surface = new VideoSurface(url);
        return true;
    }

    public void SetPaused(bool paused)
    {
    }

    public void Seek(TimeSpan position)
    {
    }

    public void StopPlayback()
    {
        _surface?.Stop();
        _surface = null;
    }

    public void Dispose() => StopPlayback();
}

[SuppressMessage(
    "Design", "CA1001", Justification = "The host disposes of the view it was handed.")]
internal sealed class VideoSurface(string url) : NativeControlHost
{
    private VideoView? _view;

    public void Stop() => _view?.StopPlayback();

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        Context context = (parent as AndroidViewControlHandle)?.View.Context
            ?? throw new InvalidOperationException("A video needs an Android view to live in.");

        MediaController controls = new(context);
        _view = new VideoView(context);
        controls.SetAnchorView(_view);
        _view.SetMediaController(controls);
        _view.SetVideoURI(global::Android.Net.Uri.Parse(url));
        _view.Start();

        // Android gives the view the video's own shape, so it needs something to be centred in.
        FrameLayout frame = new(context);
        frame.AddView(_view, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent,
            GravityFlags.Center));
        return new AndroidViewControlHandle(frame);
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Stop();
        _view = null;
        base.DestroyNativeControlCore(control);
    }
}
