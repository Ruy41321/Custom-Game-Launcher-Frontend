using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using GameLauncher.Core.Localization;
using Microsoft.Extensions.Logging;

namespace GameLauncher.Droid.Platform;

/// <summary>The one notification a download has, and the service that keeps it alive.</summary>
internal sealed partial class DownloadNotifications(
    ILocalizationService localization, ILogger<DownloadNotifications> logger)
{
    public const int DownloadId = 1;
    private const int ConfirmId = 2;
    private const int PermissionRequest = 1;
    private const string Channel = "downloads";

    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(700);

    private string _title = string.Empty;
    private long _lastShown;
    private bool _asked;

    private static Context Context => Application.Context;

    private static NotificationManager Manager =>
        (NotificationManager)Context.GetSystemService(Context.NotificationService)!;

    /// <summary>What the service shows from its first instant.</summary>
    public static Notification? Current { get; private set; }

    public void Begin(string title)
    {
        _title = title;
        AskOnce();

        using NotificationChannel channel = new(
            Channel, localization.Translate("Notification.Channel"), NotificationImportance.Low);
        Manager.CreateNotificationChannel(channel);
        Manager.Cancel(ConfirmId);
        Current = Build(localization.Translate("Notification.Installing", title), fraction: null);

        try
        {
            using Intent service = new(Context, typeof(DownloadService));
            Context.StartForegroundService(service);
        }
        catch (Java.Lang.IllegalStateException exception)
        {
            // Android would not have it. The download still runs while the launcher is open.
            LogNoService(logger, exception);
        }
    }

    public void Report(double? fraction)
    {
        if (System.Diagnostics.Stopwatch.GetElapsedTime(_lastShown) < Interval)
        {
            return;
        }

        _lastShown = System.Diagnostics.Stopwatch.GetTimestamp();
        Current = Build(localization.Translate("Notification.Installing", _title), fraction);
        if (DownloadService.IsRunning)
        {
            Manager.Notify(DownloadId, Current);
        }
    }

    public void AskToConfirm(string packageName) => Manager.Notify(
        packageName, ConfirmId, Build(
            localization.Translate("Notification.Confirm", _title), fraction: null, ongoing: false));

    public void End(string? packageName = null)
    {
        _title = string.Empty;
        Current = null;
        DownloadService.Stop();
        if (packageName is not null)
        {
            Manager.Cancel(packageName, ConfirmId);
        }
    }

    /// <summary>Asked at the first download, which is when the answer means something.</summary>
    private void AskOnce()
    {
        if (_asked || !OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return;
        }

        _asked = true;
        if (Context.CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            MainActivity.InFront?.RequestPermissions(
                [Manifest.Permission.PostNotifications], PermissionRequest);
        }
    }

    private static Notification Build(string text, double? fraction, bool ongoing = true)
    {
        using Intent open = new(Context, typeof(MainActivity));
        Notification.Builder builder = new Notification.Builder(Context, Channel)
            .SetSmallIcon(Resource.Drawable.notification_icon)!
            .SetContentTitle(text)!
            .SetOngoing(ongoing)!
            .SetAutoCancel(!ongoing)!
            .SetOnlyAlertOnce(true)!
            .SetContentIntent(PendingIntent.GetActivity(
                Context, 0, open, PendingIntentFlags.Immutable))!;

        if (ongoing)
        {
            builder.SetProgress(100, (int)((fraction ?? 0) * 100), fraction is null);
        }

        return builder.Build()!;
    }

    [LoggerMessage(
        Level = LogLevel.Warning, Message = "Android refused the download service.")]
    private static partial void LogNoService(ILogger logger, Exception exception);
}

/// <summary>Does nothing itself: while it runs, Android lets the download go on.</summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeDataSync)]
internal sealed class DownloadService : Service
{
    private static DownloadService? _running;
    private static bool _wanted;

    public static bool IsRunning => _running is not null;

    public static void Stop()
    {
        _wanted = false;
        _running?.StopSelf();
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        _wanted = true;
        _running = this;
    }

    public override StartCommandResult OnStartCommand(
        Intent? intent, StartCommandFlags flags, int startId)
    {
        // Android closes an application whose service does not show itself, so it does even when
        // the download ended first.
        Notification shown = DownloadNotifications.Current
            ?? new Notification.Builder(this, "downloads")
                .SetSmallIcon(Resource.Drawable.notification_icon)!.Build()!;

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            StartForeground(
                DownloadNotifications.DownloadId, shown, ForegroundService.TypeDataSync);
        }
        else
        {
            StartForeground(DownloadNotifications.DownloadId, shown);
        }

        if (DownloadNotifications.Current is null || !_wanted)
        {
            StopSelf();
        }

        return StartCommandResult.NotSticky;
    }

    /// <summary>Android 15 gives a day's downloads six hours. The rest needs the launcher open.</summary>
    public override void OnTimeout(int startId, ForegroundService fgsType) => StopSelf();

    public override void OnDestroy()
    {
        _running = null;
        base.OnDestroy();
    }
}
