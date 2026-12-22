namespace GameLauncher.Core.Models;

/// <summary>
/// What Android identifies an application by. An installed copy is updated only by a build with
/// the same package and signer and a version code that is not lower.
/// </summary>
public sealed record AndroidPackage
{
    public string PackageName { get; init; } = string.Empty;

    public long VersionCode { get; init; }

    public int MinSdk { get; init; }

    public int TargetSdk { get; init; }

    /// <summary>SHA-256 of the signing certificate, in lowercase hex.</summary>
    public string SignerSha256 { get; init; } = string.Empty;
}
