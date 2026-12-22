using GameLauncher.Core.Android;
using GameLauncher.Core.Api;
using GameLauncher.Core.Configuration;
using GameLauncher.Core.Downloads;
using GameLauncher.Core.Installs;
using GameLauncher.Core.Launching;
using GameLauncher.Core.Models;
using GameLauncher.Core.Platform;
using GameLauncher.Core.Updates;
using GameLauncher.Infrastructure.Downloads;
using GameLauncher.Infrastructure.Installs;
using GameLauncher.Infrastructure.Launching;
using GameLauncher.Infrastructure.Platform;
using GameLauncher.Infrastructure.Updates;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GameLauncher.Infrastructure.Tests.Downloads;

/// <summary>Everything about installing on a phone except the phone.</summary>
public sealed class ApkInstallationServiceTests : IDisposable
{
    private const string Package = "dev.studio.orbit";
    private const string Signer = "ab12";

    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private readonly TemporaryDirectory _root = new();
    private readonly IDownloadApi _downloads = Substitute.For<IDownloadApi>();
    private readonly FakeBlobFetcher _fetcher = new();
    private readonly IDiskSpaceProbe _space = Substitute.For<IDiskSpaceProbe>();
    private readonly IUserSettingsStore _settings = Substitute.For<IUserSettingsStore>();
    private readonly IApkInspector _inspector = Substitute.For<IApkInspector>();
    private readonly IDevicePackages _packages = Substitute.For<IDevicePackages>();
    private readonly IDeviceNetwork _network = Substitute.For<IDeviceNetwork>();
    private readonly FakeTimeProvider _time = new(Now);
    private readonly SqliteInstallStore _store;
    private readonly ApkInstallationService _service;

    public ApkInstallationServiceTests()
    {
        _store = new SqliteInstallStore(Path.Combine(_root.Path, "launcher.db"));
        _space.AvailableFreeBytes(Arg.Any<string>()).Returns(long.MaxValue);
        _settings.LoadAsync(Arg.Any<CancellationToken>()).Returns(new UserSettings());
        _packages.SdkVersion.Returns(36);
        OnTheDevice(null);
        TheApkIs(Declared(1));
        _fetcher.Holds("aa11", "an apk");
        _downloads.GetPlanAsync(Arg.Any<string>(), null, Arg.Any<CancellationToken>())
            .Returns(new DownloadPlan
            {
                Files = [new PlannedFile { Path = "game.apk", Sha256 = "aa11", Size = 100 }],
                DownloadBytes = 100,
            });

        _service = new ApkInstallationService(
            _downloads, _fetcher, _store, new PathProvider(userDataDirectory: _root.Path), _space,
            _settings, _inspector, _packages, _network, _time,
            NullLogger<ApkInstallationService>.Instance);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static AndroidPackage Declared(long versionCode, int minSdk = 26) => new()
    {
        PackageName = Package,
        VersionCode = versionCode,
        MinSdk = minSdk,
        SignerSha256 = Signer,
    };

    private void OnTheDevice(DevicePackage? package) =>
        _packages.Find(Package).Returns(package);

    private void TheApkIs(AndroidPackage package) =>
        _inspector.InspectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ApkInfo { Package = package });

    private static InstallRequest Build(AndroidPackage package) => new()
    {
        Game = new Game { Id = "g1", Slug = "orbit", Title = "Orbit" },
        Version = new GameVersion { Id = "v", Semver = "1." + package.VersionCode },
        Build = new GameBuild
        {
            Id = "b" + package.VersionCode,
            Platform = GamePlatform.Android,
            Architecture = BuildArchitecture.Arm64,
            TotalSizeBytes = 100,
            Android = package,
        },
    };

    private Task<InstallResult> InstallAsync(long versionCode = 1) =>
        _service.InstallAsync(Build(Declared(versionCode)), cancellationToken: Token);

    private async Task<PackageInstallFailure> RefusalOf(InstallRequest request) =>
        (await Assert.ThrowsAsync<PackageInstallException>(
            () => _service.InstallAsync(request, cancellationToken: Token))).Reason;

    private bool StagingIsEmpty =>
        !Directory.Exists(Path.Combine(_root.Path, "staging"))
        || Directory.GetFiles(
            Path.Combine(_root.Path, "staging"), "*", SearchOption.AllDirectories).Length == 0;

    public void Dispose()
    {
        _store.Dispose();
        _root.Dispose();
    }

    [Fact]
    public async Task AFreshInstallHandsTheApkToAndroidAndRecordsThePackage()
    {
        InstallResult result = await InstallAsync();

        await _packages.Received(1).InstallAsync(
            Arg.Any<string>(), Package, Arg.Any<CancellationToken>());
        InstalledGame? row = await _store.FindAsync("g1", Token);
        Assert.Equal(InstallState.Installed, row!.State);
        Assert.Equal(Package, row.Entrypoint);
        Assert.Empty(row.InstallDirectory);
        Assert.False(result.WasUpdate);
        Assert.True(StagingIsEmpty);
    }

    [Fact]
    public async Task WhatIsAlreadyOnThePhoneIsRecordedWithoutADownload()
    {
        OnTheDevice(new DevicePackage(Package, 1, "AB12"));

        InstallResult result = await InstallAsync();

        Assert.Equal(0, result.DownloadedBytes);
        Assert.Empty(_fetcher.Fetched);
        Assert.Equal("b1", (await _store.FindAsync("g1", Token))!.BuildId);
    }

    [Fact]
    public async Task AnUpdateReplacesTheRow()
    {
        await InstallAsync();
        OnTheDevice(new DevicePackage(Package, 1, Signer));
        TheApkIs(Declared(2));

        InstallResult result = await InstallAsync(2);

        Assert.True(result.WasUpdate);
        Assert.Equal("b2", (await _store.FindAsync("g1", Token))!.BuildId);
    }

    // Everything Android would refuse at the end of a download is said before it starts.
    [Theory]
    [InlineData(1, Signer, 37, PackageInstallFailure.DeviceTooOld)]
    [InlineData(1, "other", 26, PackageInstallFailure.SignatureConflict)]
    [InlineData(9, Signer, 26, PackageInstallFailure.Downgrade)]
    public async Task WhatAndroidWouldRefuseIsNotDownloaded(
        long present, string signer, int minSdk, PackageInstallFailure expected)
    {
        OnTheDevice(new DevicePackage(Package, present, signer));

        Assert.Equal(expected, await RefusalOf(Build(Declared(2, minSdk))));
        Assert.Empty(_fetcher.Fetched);
    }

    [Fact]
    public async Task AnApkThatIsNotTheDeclaredOneNeverReachesAndroid()
    {
        TheApkIs(Declared(1) with { SignerSha256 = "somebody-else" });

        Assert.Equal(PackageInstallFailure.WrongPackage, await RefusalOf(Build(Declared(1))));
        await _packages.DidNotReceiveWithAnyArgs().InstallAsync(default!, default!, Token);
        Assert.Null(await _store.FindAsync("g1", Token));
    }

    [Fact]
    public async Task MobileDataIsRefusedUnlessItWasAllowed()
    {
        _network.IsMetered.Returns(true);
        Assert.Equal(PackageInstallFailure.MobileData, await RefusalOf(Build(Declared(1))));

        _settings.LoadAsync(Arg.Any<CancellationToken>())
            .Returns(new UserSettings { DownloadOnWifiOnly = false });
        Assert.Equal(InstallState.Installed, (await InstallAsync()).Install.State);
    }

    // Android replaces an application completely or not at all.
    [Fact]
    public async Task DecliningAnUpdateLeavesTheOldVersionPlayableAndKeepsTheDownload()
    {
        await InstallAsync();
        OnTheDevice(new DevicePackage(Package, 1, Signer));
        TheApkIs(Declared(2));
        _packages.InstallAsync(Arg.Any<string>(), Package, Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(() => InstallAsync(2));

        InstalledGame? row = await _store.FindAsync("g1", Token);
        Assert.Equal("b1", row!.BuildId);
        Assert.Equal(InstallState.Installed, row.State);
        Assert.False(StagingIsEmpty);
    }

    [Fact]
    public async Task DecliningTheFirstInstallLeavesNoRow()
    {
        _packages.InstallAsync(Arg.Any<string>(), Package, Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(() => InstallAsync());

        Assert.Null(await _store.FindAsync("g1", Token));
    }

    [Fact]
    public async Task AGameRemovedFromThePhonesSettingsIsForgotten()
    {
        await InstallAsync();

        await _service.RecoverAsync(Token);

        Assert.Null(await _store.FindAsync("g1", Token));
    }

    // The confirmation screen puts the launcher in the background, and coming back recovers.
    [Fact]
    public async Task RecoveringWhileAndroidAsksLeavesTheInstallAlone()
    {
        TaskCompletionSource answer = new();
        _packages.InstallAsync(Arg.Any<string>(), Package, Arg.Any<CancellationToken>())
            .Returns(answer.Task);

        Task<InstallResult> installing = InstallAsync();
        while (await _store.FindAsync("g1", Token) is null)
        {
            await Task.Delay(5, Token);
        }

        await _service.RecoverAsync(Token);
        Assert.Equal(InstallState.Applying, (await _store.FindAsync("g1", Token))!.State);

        answer.SetResult();
        Assert.Equal(InstallState.Installed, (await installing).Install.State);
    }

    [Fact]
    public async Task AnInstallCutShortIsRepairedByInstallingAgain()
    {
        await InstallAsync();
        OnTheDevice(new DevicePackage(Package, 1, Signer));
        InstalledGame row = (await _store.FindAsync("g1", Token))!;
        await _store.SaveAsync(row with { State = InstallState.Applying }, Token);

        await _service.RecoverAsync(Token);
        Assert.Equal(InstallState.Broken, (await _store.FindAsync("g1", Token))!.State);

        await InstallAsync();
        Assert.Equal(InstallState.Installed, (await _store.FindAsync("g1", Token))!.State);
        Assert.Single(_fetcher.Fetched);
    }

    [Fact]
    public async Task UninstallingAsksAndroidAndKeepsTheRowIfTheUserDeclines()
    {
        await InstallAsync();
        OnTheDevice(new DevicePackage(Package, 1, Signer));
        _packages.UninstallAsync(Package, Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => _service.UninstallAsync("g1", Token));
        Assert.NotNull(await _store.FindAsync("g1", Token));

        _packages.UninstallAsync(Package, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        Assert.Equal(100, (await _service.UninstallAsync("g1", Token)).FreedBytes);
        Assert.Null(await _store.FindAsync("g1", Token));
    }

    [Fact]
    public async Task PlayingOpensThePackageAndRemembersWhen()
    {
        PackageGameLauncher launcher = new(_store, _packages, _time);
        await InstallAsync();

        GameLaunchException gone = await Assert.ThrowsAsync<GameLaunchException>(
            () => launcher.LaunchAsync("g1", Token));
        Assert.Equal(LaunchFailure.NotInstalled, gone.Reason);

        OnTheDevice(new DevicePackage(Package, 1, Signer));
        _packages.Launch(Package).Returns(true);
        await launcher.LaunchAsync("g1", Token);

        Assert.NotNull((await _store.FindAsync("g1", Token))!.LastPlayedAt);
        Assert.False(launcher.IsRunning("g1"));
    }

    [Fact]
    public async Task ALauncherUpdateForAnotherPackageIsRefused()
    {
        ApkUpdateInstaller installer = new(_packages, _inspector, "dev.other.launcher");
        ReleaseDocument release = new();

        await Assert.ThrowsAsync<PackageInstallException>(
            () => installer.StartAsync(release, "update.apk", Token));

        await new ApkUpdateInstaller(_packages, _inspector, Package)
            .StartAsync(release, "update.apk", Token);
        await _packages.Received(1).InstallAsync(
            "update.apk", Package, Arg.Any<CancellationToken>());
    }
}
