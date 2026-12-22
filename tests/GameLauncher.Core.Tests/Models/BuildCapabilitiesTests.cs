using GameLauncher.Core.Models;

namespace GameLauncher.Core.Tests.Models;

public sealed class BuildCapabilitiesTests
{
    [Fact]
    public void AServerThatSaysNothingDoesNotAcceptAndroid()
    {
        Assert.False(ServerCapabilities.Fallback.Builds.Accepts(GamePlatform.Android));
        Assert.True(ServerCapabilities.Fallback.Builds.Accepts(GamePlatform.MacOs));
    }

    [Fact]
    public void ANamedPlatformIsAccepted() => Assert.True(
        new BuildCapabilities { Platforms = ["windows", "android"] }.Accepts(GamePlatform.Android));
}
