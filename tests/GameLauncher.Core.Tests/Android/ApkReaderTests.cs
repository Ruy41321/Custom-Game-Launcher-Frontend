using GameLauncher.Core.Android;
using GameLauncher.Core.Models;

namespace GameLauncher.Core.Tests.Android;

/// <summary>Against packages the real Android tools built, not against this project's idea of one.</summary>
public sealed class ApkReaderTests
{
    /// <summary>What <c>apksigner verify --print-certs</c> prints for the fixture.</summary>
    private const string FixtureSigner =
        "9d09e5df2b51ee599734751cc7bdc1213273d2c799f4f5915ebe2dcc8c9c0781";

    private static byte[] Fixture(string name)
    {
        using Stream resource = typeof(ApkReaderTests).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"No fixture called {name}.");
        using MemoryStream copy = new();
        resource.CopyTo(copy);
        return copy.ToArray();
    }

    private static ApkInfo Read(string name) => ApkReader.Read(new MemoryStream(Fixture(name)));

    [Fact]
    public void AnOrdinaryPackageSaysWhatItIs()
    {
        ApkInfo apk = Read("ok.apk");

        Assert.Equal(
            new AndroidPackage
            {
                PackageName = "com.example.fixture",
                VersionCode = 12,
                MinSdk = 26,
                TargetSdk = 35,
                SignerSha256 = FixtureSigner,
            },
            apk.Package);
        Assert.Equal("1.2.0", apk.VersionName);
        Assert.False(apk.SignedWithDebugKey);
    }

    [Fact]
    public void ASignerIsFoundInTheNewerSchemeToo() =>
        Assert.Equal(FixtureSigner, Read("v3only.apk").Package.SignerSha256);

    [Fact]
    public void ADebugKeyIsRecognised() => Assert.True(Read("debug.apk").SignedWithDebugKey);

    [Theory]
    [InlineData("split.apk", ApkProblem.Incomplete)]
    [InlineData("x86.apk", ApkProblem.WrongArchitecture)]
    [InlineData("unsigned.apk", ApkProblem.NotSigned)]
    public void AMistakeIsNamedBeforeTheUpload(string name, ApkProblem expected) =>
        Assert.Equal(expected, Assert.Throws<ApkException>(() => Read(name)).Problem);

    [Fact]
    public void SomethingElseIsNotAnApk()
    {
        foreach (byte[] content in (byte[][])[[], "MZ, a desktop executable"u8.ToArray()])
        {
            ApkException exception = Assert.Throws<ApkException>(
                () => ApkReader.Read(new MemoryStream(content)));
            Assert.Equal(ApkProblem.NotAnApk, exception.Problem);
        }
    }

    // The file is chosen by hand and may be anything, so the only two outcomes are an answer and
    // an ApkException. Any other exception would close the launcher.
    [Fact]
    public void ADamagedPackageNeverFailsInAnyOtherWay()
    {
        byte[] whole = Fixture("ok.apk");
        Random random = new(20261222);

        for (int round = 0; round < 3000; round++)
        {
            byte[] damaged = [.. whole];
            for (int hit = 0; hit < 4; hit++)
            {
                damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            }

            ReadTolerating(damaged);
        }

        for (int length = 0; length < whole.Length; length += 7)
        {
            ReadTolerating(whole[..length]);
        }
    }

    /// <summary>The same for the manifest itself, which compression hides from the test above.</summary>
    [Fact]
    public void ADamagedManifestNeverFailsInAnyOtherWay()
    {
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(Fixture("ok.apk")));
        using Stream entry = archive.GetEntry("AndroidManifest.xml")!.Open();
        using MemoryStream copy = new();
        entry.CopyTo(copy);
        byte[] manifest = copy.ToArray();
        Random random = new(20261222);

        for (int round = 0; round < 3000; round++)
        {
            byte[] damaged = [.. manifest];
            damaged[random.Next(damaged.Length)] = (byte)random.Next(256);

            using MemoryStream package = new();
            using (var zip = new System.IO.Compression.ZipArchive(
                package, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            {
                using Stream target = zip.CreateEntry("AndroidManifest.xml").Open();
                target.Write(damaged);
            }

            ReadTolerating(package.ToArray());
        }
    }

    private static void ReadTolerating(byte[] content)
    {
        try
        {
            ApkReader.Read(new MemoryStream(content));
        }
        catch (ApkException)
        {
            // The expected refusal.
        }
    }
}
