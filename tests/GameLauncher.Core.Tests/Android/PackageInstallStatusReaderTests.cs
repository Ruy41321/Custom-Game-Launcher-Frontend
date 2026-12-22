using GameLauncher.Core.Android;

namespace GameLauncher.Core.Tests.Android;

public sealed class PackageInstallStatusReaderTests
{
    [Theory]
    [InlineData(3, "INSTALL_FAILED_ABORTED: User rejected permissions", null)]
    [InlineData(2, null, PackageInstallFailure.Blocked)]
    [InlineData(5, "INSTALL_FAILED_UPDATE_INCOMPATIBLE", PackageInstallFailure.SignatureConflict)]
    [InlineData(7, "INSTALL_FAILED_NO_MATCHING_ABIS", PackageInstallFailure.Incompatible)]
    [InlineData(7, "INSTALL_FAILED_OLDER_SDK", PackageInstallFailure.DeviceTooOld)]
    [InlineData(1, "INSTALL_FAILED_VERSION_DOWNGRADE", PackageInstallFailure.Downgrade)]
    [InlineData(1, null, PackageInstallFailure.Failed)]
    [InlineData(99, "something new", PackageInstallFailure.Failed)]
    public void EveryAnswerHasAReason(int status, string? message, PackageInstallFailure? expected) =>
        Assert.Equal(expected, PackageInstallStatusReader.ReasonOf(status, message));
}
