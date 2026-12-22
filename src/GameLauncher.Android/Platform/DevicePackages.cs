using System.Collections.Concurrent;
using System.Security.Cryptography;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using GameLauncher.Core.Android;
using Microsoft.Extensions.Logging;

namespace GameLauncher.Droid.Platform;

/// <summary>
/// Android's own installer. Committing a session answers through a broadcast, first with the
/// screen the user has to confirm on and then with the outcome.
/// </summary>
internal sealed partial class DevicePackages(
    DownloadNotifications notifications, ILogger<DevicePackages> logger) : IDevicePackages
{
    private const int BufferSize = 1 << 20;

    private static readonly ConcurrentDictionary<int, Request> Waiting = new();
    private static int _lastRemoval;
    private static Intent? _held;

    private static Context Context => Application.Context;

    private static PackageManager Packages => Context.PackageManager!;

    public int SdkVersion => (int)Build.VERSION.SdkInt;

    public DevicePackage? Find(string packageName)
    {
        try
        {
            PackageInfo? found;
            byte[]? certificate;

            if (OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                found = Packages.GetPackageInfo(packageName, PackageInfoFlags.SigningCertificates);
                certificate = found?.SigningInfo?.GetApkContentsSigners()?[0].ToByteArray();
                return found is null || certificate is null
                    ? null
                    : new DevicePackage(packageName, found.LongVersionCode, HashOf(certificate));
            }

#pragma warning disable CA1422 // The only way to ask before Android 9.
            found = Packages.GetPackageInfo(packageName, PackageInfoFlags.Signatures);
            certificate = found?.Signatures?[0].ToByteArray();
            return found is null || certificate is null
                ? null
                : new DevicePackage(packageName, found.VersionCode, HashOf(certificate));
#pragma warning restore CA1422
        }
        catch (PackageManager.NameNotFoundException)
        {
            return null;
        }
    }

    public async Task InstallAsync(
        string apkPath, string packageName, CancellationToken cancellationToken = default)
    {
        PackageInstaller installer = Packages.PackageInstaller;
        using PackageInstaller.SessionParams parameters = new(PackageInstallMode.FullInstall);
        parameters.SetAppPackageName(packageName);
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            // Android still asks unless this launcher is what installed the application.
            parameters.SetRequireUserAction((int)PackageInstallUserAction.NotRequired);
        }

        int id = installer.CreateSession(parameters);
        try
        {
            await Task.Run(
                () => WriteAsync(installer, id, apkPath, cancellationToken), cancellationToken)
                .ConfigureAwait(false);

            using PackageInstaller.Session session = installer.OpenSession(id);
            await AnswerAsync(
                id, packageName, InstallResultReceiver.Installed,
                sender => session.Commit(sender), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Abandon(installer, id);
            if (exception is Java.IO.IOException or Java.Lang.SecurityException)
            {
                throw new PackageInstallException(
                    PackageInstallFailure.Failed, "Android's installer failed.", exception);
            }

            throw;
        }
    }

    public Task UninstallAsync(string packageName, CancellationToken cancellationToken = default) =>
        AnswerAsync(
            Interlocked.Decrement(ref _lastRemoval), packageName, InstallResultReceiver.Removed,
            sender => Packages.PackageInstaller.Uninstall(packageName, sender), cancellationToken);

    public bool Launch(string packageName)
    {
        using Intent? intent = Packages.GetLaunchIntentForPackage(packageName);
        if (intent is null)
        {
            return false;
        }

        intent.AddFlags(ActivityFlags.NewTask);
        Context.StartActivity(intent);
        return true;
    }

    /// <summary>
    /// Android refuses to open a screen over whatever the user is doing, so a confirmation that
    /// arrives while the launcher is in the background waits for it to come back.
    /// </summary>
    public static void ShowHeldConfirmation()
    {
        if (MainActivity.InFront is { } activity
            && Interlocked.Exchange(ref _held, null) is { } confirmation)
        {
            activity.StartActivity(confirmation);
        }
    }

    internal static void OnAnswer(int id, int status, string? message, Intent? confirmation)
    {
        if (!Waiting.TryGetValue(id, out Request? request))
        {
            return;
        }

        if (status == (int)PackageInstallStatus.PendingUserAction && confirmation is not null)
        {
            _held = confirmation;
            if (MainActivity.InFront is null)
            {
                request.Notifications.AskToConfirm(request.PackageName);
            }

            ShowHeldConfirmation();
            return;
        }

        LogAnswer(request.Logger, request.PackageName, status, message);
        if (status == PackageInstallStatusReader.Success)
        {
            request.Completion.TrySetResult();
        }
        else if (PackageInstallStatusReader.ReasonOf(status, message) is { } reason)
        {
            request.Completion.TrySetException(
                new PackageInstallException(reason, message ?? $"Status {status}."));
        }
        else
        {
            request.Completion.TrySetCanceled();
        }
    }

    private async Task AnswerAsync(
        int id, string packageName, string action, Action<IntentSender> start,
        CancellationToken cancellationToken)
    {
        Request request = new(
            packageName,
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            notifications,
            logger);
        Waiting[id] = request;

        try
        {
            using Intent answer = new(Context, typeof(InstallResultReceiver));
            answer.SetAction(action);
            answer.PutExtra(InstallResultReceiver.Id, id);

            // Mutable because the installer writes its answer into it.
            PendingIntentFlags flags = PendingIntentFlags.UpdateCurrent;
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                flags |= PendingIntentFlags.Mutable;
            }

            start(PendingIntent.GetBroadcast(Context, id, answer, flags)!.IntentSender);

            using (cancellationToken.Register(
                () => request.Completion.TrySetCanceled(cancellationToken)))
            {
                await request.Completion.Task.ConfigureAwait(false);
            }
        }
        finally
        {
            Waiting.TryRemove(id, out _);
            _held = null;
        }
    }

    private static async Task WriteAsync(
        PackageInstaller installer, int id, string apkPath, CancellationToken cancellationToken)
    {
        using PackageInstaller.Session session = installer.OpenSession(id);
        await using FileStream source = File.OpenRead(apkPath);
        await using Stream destination = session.OpenWrite("base", 0, source.Length);
        await source.CopyToAsync(destination, BufferSize, cancellationToken).ConfigureAwait(false);
        session.Fsync(destination);
    }

    private static void Abandon(PackageInstaller installer, int id)
    {
        try
        {
            installer.AbandonSession(id);
        }
        catch (Java.Lang.Throwable)
        {
            // Already gone, which is what was wanted.
        }
    }

    private static string HashOf(byte[] certificate) =>
        Convert.ToHexStringLower(SHA256.HashData(certificate));

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Android answered {Status} for {PackageName}: {Answer}")]
    private static partial void LogAnswer(
        ILogger logger, string packageName, int status, string? answer);

    private sealed record Request(
        string PackageName,
        TaskCompletionSource Completion,
        DownloadNotifications Notifications,
        ILogger Logger);
}

[BroadcastReceiver(Exported = false)]
internal sealed class InstallResultReceiver : BroadcastReceiver
{
    public const string Installed = "installed";
    public const string Removed = "removed";
    public const string Id = "request";

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent is null)
        {
            return;
        }

        Intent? confirmation;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            confirmation = intent.GetParcelableExtra(
                Intent.ExtraIntent, Java.Lang.Class.FromType(typeof(Intent))) as Intent;
        }
        else
        {
#pragma warning disable CA1422 // The typed overload is newer than the oldest Android supported.
            confirmation = intent.GetParcelableExtra(Intent.ExtraIntent) as Intent;
#pragma warning restore CA1422
        }

        DevicePackages.OnAnswer(
            intent.GetIntExtra(Id, 0),
            intent.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure),
            intent.GetStringExtra(PackageInstaller.ExtraStatusMessage),
            confirmation);
    }
}
