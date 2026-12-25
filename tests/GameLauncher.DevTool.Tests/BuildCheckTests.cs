using GameLauncher.Core.Android;
using GameLauncher.Core.Models;
using GameLauncher.DevTool.Checks;
using NSubstitute;

namespace GameLauncher.DevTool.Tests;

public sealed class BuildCheckTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("gldev-check-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string path, long size = 1)
    {
        string file = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using FileStream stream = File.Create(file);
        stream.SetLength(size);
    }

    private async Task<string[]> CodesAsync(string executable, string directory = "") =>
        [.. (await RunAsync(executable, directory)).Findings.Select(finding => finding.Code)];

    private Task<BuildReport> RunAsync(string executable, string directory = "") =>
        new BuildCheck(Substitute.For<IApkInspector>()).RunAsync(
            Path.Combine(_root, directory),
            executable,
            GamePlatform.Windows,
            ServerCapabilities.Fallback,
            TestContext.Current.CancellationToken);

    /// <summary>What was published once by mistake: the program without the game.</summary>
    [Fact]
    public async Task AnUnrealProgramWithoutItsContentIsAnError()
    {
        Write("Game/Binaries/Win64/Game-Win64-Shipping.exe");
        Write("Game/Binaries/Win64/Game.exe");

        Assert.Equal(["unreal-content-missing"], await CodesAsync("Game/Binaries/Win64/Game-Win64-Shipping.exe"));
        // Pointed straight at the folder, where only its place says what it is.
        Assert.Equal(["unreal-content-missing"], await CodesAsync("Game.exe", "Game/Binaries/Win64"));
    }

    [Theory]
    [InlineData("pak")]
    [InlineData("ucas")]
    [InlineData("utoc")]
    public async Task AnUnrealBuildWithContentIsFine(string extension)
    {
        Write("Game.exe");
        Write("Game/Binaries/Win64/Game-Win64-Shipping.exe");
        Write($"Game/Content/Paks/Game-Windows.{extension}");

        BuildReport report = await RunAsync("Game.exe");

        Assert.Empty(report.Findings);
        Assert.Equal("Unreal", report.Engine);
    }

    [Fact]
    public async Task LargeSymbolsAreAWarningAndSmallOnesAreNot()
    {
        Write("Game.exe");
        Write("Small.pdb", 1000);
        Assert.Empty(await CodesAsync("Game.exe"));

        Write("Game.pdb", BuildCheck.NotableSymbolBytes);
        BuildReport report = await RunAsync("Game.exe");
        Assert.Equal("debug-symbols", Assert.Single(report.Findings).Code);
        Assert.False(report.HasErrors);
    }

    [Fact]
    public async Task AUnityBuildNeedsItsDataFolder()
    {
        Write("Game.exe");
        Write("UnityPlayer.dll");
        Assert.Equal(["unity-data-missing"], await CodesAsync("Game.exe"));

        Write("Game_Data/globalgamemanagers");
        Assert.Empty(await CodesAsync("Game.exe"));
    }

    [Fact]
    public async Task NamesWhatShouldNotLeaveTheDevelopersComputer()
    {
        Write("Game.exe");
        Write(".env");
        Write(".git/HEAD");
        Write("Game_BurstDebugInformation_DoNotShip/a.txt");

        Assert.Equal(
            ["not-for-shipping", "possible-secrets", "git-folder"], await CodesAsync("Game.exe"));
    }

    [Fact]
    public async Task AFolderOrProgramThatIsNotThereIsAnError()
    {
        Assert.Equal(["directory-missing"], await CodesAsync("Game.exe", "nowhere"));
        Assert.Equal(["empty"], await CodesAsync("Game.exe"));
        Write("Other.txt");
        Assert.Equal(["executable-missing"], await CodesAsync("Game.exe"));
        Assert.Equal(["not-an-exe"], await CodesAsync("Other.txt"));
    }
}
