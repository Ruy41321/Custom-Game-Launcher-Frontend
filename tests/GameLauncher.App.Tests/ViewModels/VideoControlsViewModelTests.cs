using GameLauncher.UI.Services;
using GameLauncher.UI.ViewModels;
using NSubstitute;

namespace GameLauncher.App.Tests.ViewModels;

public sealed class VideoControlsViewModelTests
{
    private readonly IVideoPlayback _playback = Substitute.For<IVideoPlayback>();

    public VideoControlsViewModelTests()
    {
        _playback.Volume = 80;
        _playback.Duration.Returns(TimeSpan.FromSeconds(60));
    }

    private void Reports(double position)
    {
        _playback.Position.Returns(TimeSpan.FromSeconds(position));
        _playback.Changed += Raise.Event<EventHandler>(this, EventArgs.Empty);
    }

    private VideoControlsViewModel Playing(double position = 0)
    {
        VideoControlsViewModel controls = new(_playback);
        controls.Reset(isActive: true);
        Reports(position);
        _playback.ClearReceivedCalls();
        return controls;
    }

    /// <summary>What the player says moves the bar, and moving the bar must not then move the player.</summary>
    [Fact]
    public void TheBarFollowsTheVideoWithoutSeeking()
    {
        VideoControlsViewModel controls = Playing();

        Reports(12);

        Assert.Equal(12, controls.Position);
        Assert.Equal("0:12 / 1:00", controls.TimeText);
        _playback.DidNotReceive().Seek(Arg.Any<TimeSpan>());
    }

    [Fact]
    public void SkippingStaysInsideTheVideo()
    {
        VideoControlsViewModel controls = Playing(position: 4);

        controls.SkipBackCommand.Execute(null);
        _playback.Received(1).Seek(TimeSpan.Zero);

        controls.Position = 55;
        controls.SkipForwardCommand.Execute(null);
        _playback.Received(1).Seek(TimeSpan.FromSeconds(59.5));
    }

    /// <summary>The player goes on reporting the old place for a moment after being moved.</summary>
    [Fact]
    public void AReportFromBeforeTheMoveDoesNotPullTheThumbBack()
    {
        VideoControlsViewModel controls = Playing(position: 5);

        controls.Position = 40;
        Reports(5.2);
        Assert.Equal(40, controls.Position);

        Reports(40.3);
        Reports(41);
        Assert.Equal(41, controls.Position);
    }

    [Fact]
    public void PausingAndGoingOnReachThePlayer()
    {
        VideoControlsViewModel controls = Playing();

        controls.TogglePause();
        _playback.Received(1).SetPaused(true);
        Assert.True(controls.IsPaused);

        controls.TogglePause();
        _playback.Received(1).SetPaused(false);
    }

    [Fact]
    public void MutingKeepsTheVolumeToComeBackTo()
    {
        VideoControlsViewModel controls = Playing();
        controls.Volume = 35;
        Assert.Equal(35, _playback.Volume);

        controls.ToggleMuteCommand.Execute(null);
        Assert.Equal(0, _playback.Volume);
        Assert.Equal(35, controls.Volume);

        controls.ToggleMuteCommand.Execute(null);
        Assert.Equal(35, _playback.Volume);
    }

    [Fact]
    public void NothingIsHeardFromAVideoThatWasStopped()
    {
        VideoControlsViewModel controls = Playing(position: 5);
        int ended = 0;
        controls.Ended += (_, _) => ended++;

        controls.Reset(isActive: false);
        _playback.HasEnded.Returns(true);
        Reports(6);
        Assert.Equal(0, controls.Position);
        Assert.Equal(0, ended);

        controls.Reset(isActive: true);
        Reports(60);
        Assert.Equal(1, ended);
    }
}
