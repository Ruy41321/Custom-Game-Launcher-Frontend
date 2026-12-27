using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Activity;
using Avalonia.Android;
using GameLauncher.Droid.Platform;
using GameLauncher.Mobile;

namespace GameLauncher.Droid;

[Activity(
    MainLauncher = true,
    Theme = "@style/LauncherTheme",
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize
        | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode
        | ConfigChanges.FontScale | ConfigChanges.Density | ConfigChanges.Keyboard
        | ConfigChanges.KeyboardHidden | ConfigChanges.LayoutDirection | ConfigChanges.Locale)]
public sealed class MainActivity : AvaloniaMainActivity
{
    /// <summary>The activity in front, or null while the launcher is in the background.</summary>
    public static MainActivity? InFront { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        OnBackPressedDispatcher.AddCallback(this, new BackCallback(this));
    }

    protected override void OnResume()
    {
        base.OnResume();
        InFront = this;

        DevicePackages.ShowHeldConfirmation();
        (Avalonia.Application.Current as MobileApp)?.Resume();
    }

    protected override void OnPause()
    {
        InFront = null;
        base.OnPause();
    }

    /// <summary>Not at OnPause, which also comes for a dialog over a page that is still there.</summary>
    protected override void OnStop()
    {
        (Avalonia.Application.Current as MobileApp)?.Suspend();
        base.OnStop();
    }

    /// <summary>
    /// Android 16 no longer calls <c>OnBackPressed</c>, which is what the toolkit listens to. At
    /// the first page the launcher steps aside rather than closing: a download may be running.
    /// </summary>
    private sealed class BackCallback(MainActivity activity) : OnBackPressedCallback(enabled: true)
    {
        public override void HandleOnBackPressed()
        {
            if ((Avalonia.Application.Current as MobileApp)?.HandleBack() != true)
            {
                activity.MoveTaskToBack(nonRoot: true);
            }
        }
    }
}
