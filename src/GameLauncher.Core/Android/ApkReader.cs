using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using GameLauncher.Core.Models;

namespace GameLauncher.Core.Android;

/// <summary>Why a file cannot be published as an Android build.</summary>
public enum ApkProblem
{
    /// <summary>Not an Android application package, or a damaged one.</summary>
    NotAnApk,

    /// <summary>One piece of a split application, which does not install on its own.</summary>
    Incomplete,

    /// <summary>Unsigned, or signed only with the scheme Android 11 stopped accepting.</summary>
    NotSigned,

    /// <summary>Carries native code, and none of it for the processor phones have.</summary>
    WrongArchitecture,
}

public sealed class ApkException(ApkProblem problem, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public ApkProblem Problem { get; } = problem;
}

/// <summary>What an APK says about itself.</summary>
public sealed record ApkInfo
{
    public required AndroidPackage Package { get; init; }

    /// <summary>Empty when the name is a resource rather than text.</summary>
    public string VersionName { get; init; } = string.Empty;

    /// <summary>
    /// Signed with the key the Android tools generate on each development machine. It installs,
    /// and the next build made on another machine will not be accepted as an update to it.
    /// </summary>
    public bool SignedWithDebugKey { get; init; }
}

/// <summary>
/// Reads the four facts the server needs from an APK: its package, its version code, the Android
/// versions it supports and who signed it.
///
/// It does not verify the signature. The phone does, on the real file, before installing it; what
/// matters here is telling a publisher about a mistake before the upload.
///
/// Every length in the file is checked against the bytes that are there, and anything out of place
/// is <see cref="ApkProblem.NotAnApk"/>.
/// </summary>
public static class ApkReader
{
    private const string ManifestName = "AndroidManifest.xml";

    /// <summary>The architecture an Android build is published for.</summary>
    private const string SupportedAbi = "arm64-v8a";

    /// <summary>Far above a real one, and what stops an entry that inflates without end.</summary>
    private const int MaxManifestBytes = 4 * 1024 * 1024;

    private const int MaxSigningBlockBytes = 16 * 1024 * 1024;

    private const uint SchemeV2 = 0x7109871a;
    private const uint SchemeV3 = 0xf05368c0;

    public static ApkInfo Read(Stream apk)
    {
        try
        {
            Dictionary<uint, object> manifest = ReadManifest(apk, out List<string> abis);

            if (manifest.ContainsKey(BinaryManifest.Split))
            {
                throw new ApkException(
                    ApkProblem.Incomplete, "This is one part of a split application.");
            }

            if (abis.Count > 0 && !abis.Contains(SupportedAbi))
            {
                throw new ApkException(
                    ApkProblem.WrongArchitecture,
                    $"It contains {string.Join(", ", abis)} and not {SupportedAbi}.");
            }

            byte[] certificate = ReadSigner(apk);
            long versionCode = manifest.GetValueOrDefault(BinaryManifest.VersionCode) as int? ?? 0;
            int minSdk = manifest.GetValueOrDefault(BinaryManifest.MinSdk) as int? ?? 1;

            // The upper half exists for stores that outgrew 32 bits. The server's limit is the
            // one Google Play applies, which a package using it is above by definition.
            if (manifest.GetValueOrDefault(BinaryManifest.VersionCodeMajor) is int major and > 0)
            {
                versionCode |= (long)major << 32;
            }

            return new ApkInfo
            {
                Package = new AndroidPackage
                {
                    PackageName = manifest.GetValueOrDefault(BinaryManifest.Package) as string
                        ?? throw NotAnApk("its manifest names no package"),
                    VersionCode = versionCode,
                    MinSdk = minSdk,
                    TargetSdk = Math.Max(
                        minSdk,
                        manifest.GetValueOrDefault(BinaryManifest.TargetSdk) as int? ?? minSdk),
                    SignerSha256 = Convert.ToHexStringLower(SHA256.HashData(certificate)),
                },
                VersionName =
                    manifest.GetValueOrDefault(BinaryManifest.VersionName) as string ?? string.Empty,
                SignedWithDebugKey = IsDebugCertificate(certificate),
            };
        }
        catch (Exception exception) when (
            exception is InvalidDataException or ArgumentException or EndOfStreamException
                or OverflowException or IndexOutOfRangeException)
        {
            throw new ApkException(
                ApkProblem.NotAnApk, "The file is not a readable Android package.", exception);
        }
    }

    private static ApkException NotAnApk(string why) => new(ApkProblem.NotAnApk, why);

    private static Dictionary<uint, object> ReadManifest(Stream apk, out List<string> abis)
    {
        apk.Position = 0;
        using ZipArchive archive = new(apk, ZipArchiveMode.Read, leaveOpen: true);

        abis =
        [
            .. archive.Entries
                .Select(entry => entry.FullName.Split('/'))
                .Where(parts => parts is ["lib", _, _])
                .Select(parts => parts[1])
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];

        ZipArchiveEntry entry = archive.GetEntry(ManifestName)
            ?? throw NotAnApk($"it has no {ManifestName}");

        using Stream content = entry.Open();
        byte[] buffer = new byte[Math.Clamp(entry.Length, 0, MaxManifestBytes)];
        int read = content.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);

        return BinaryManifest.Read(buffer.AsSpan(0, read));
    }

    /// <summary>
    /// The signing certificate, from the block that sits between the files and the ZIP directory.
    /// The v2 one is preferred to v3: they differ only after a key rotation, where v2 keeps naming
    /// the original key, and the original is the identity an application is updated under.
    /// </summary>
    private static byte[] ReadSigner(Stream apk)
    {
        long directory = DirectoryOffset(apk);
        const int footerBytes = 24;

        if (directory < footerBytes)
        {
            throw Unsigned();
        }

        byte[] footer = ReadAt(apk, directory - footerBytes, footerBytes);
        if (!footer.AsSpan(8).SequenceEqual("APK Sig Block 42"u8))
        {
            throw Unsigned();
        }

        long size = BinaryPrimitives.ReadInt64LittleEndian(footer);
        if (size is < footerBytes or > MaxSigningBlockBytes || size > directory - 8)
        {
            throw NotAnApk("its signing block has an impossible size");
        }

        ReadOnlySpan<byte> pairs = ReadAt(apk, directory - size, (int)size - footerBytes);
        byte[]? v3 = null;

        while (pairs.Length >= 12)
        {
            int length = checked((int)BinaryPrimitives.ReadInt64LittleEndian(pairs));
            ReadOnlySpan<byte> pair = pairs.Slice(8, length);
            pairs = pairs[(8 + length)..];

            switch (BinaryPrimitives.ReadUInt32LittleEndian(pair))
            {
                case SchemeV2:
                    return CertificateOf(pair[4..]);
                case SchemeV3:
                    v3 = CertificateOf(pair[4..]);
                    break;
                default:
                    break;
            }
        }

        return v3 ?? throw Unsigned();
    }

    /// <summary>signers → first signer → signed data → (digests, certificates) → first one.</summary>
    private static byte[] CertificateOf(ReadOnlySpan<byte> block)
    {
        ReadOnlySpan<byte> signers = Prefixed(ref block);
        ReadOnlySpan<byte> signer = Prefixed(ref signers);
        ReadOnlySpan<byte> signedData = Prefixed(ref signer);
        _ = Prefixed(ref signedData);
        ReadOnlySpan<byte> certificates = Prefixed(ref signedData);
        return Prefixed(ref certificates).ToArray();
    }

    private static ReadOnlySpan<byte> Prefixed(ref ReadOnlySpan<byte> data)
    {
        int length = BinaryPrimitives.ReadInt32LittleEndian(data);
        ReadOnlySpan<byte> value = data.Slice(4, length);
        data = data[(4 + length)..];
        return value;
    }

    private static long DirectoryOffset(Stream apk)
    {
        const int recordBytes = 22;
        int length = (int)Math.Min(apk.Length, recordBytes + ushort.MaxValue);
        byte[] tail = ReadAt(apk, apk.Length - length, length);

        int record = tail.AsSpan().LastIndexOf("PK\u0005\u0006"u8);
        if (record < 0 || tail.Length - record < recordBytes)
        {
            throw NotAnApk("it is not a ZIP archive");
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(record + 16));
    }

    private static byte[] ReadAt(Stream stream, long offset, int length)
    {
        byte[] buffer = new byte[length];
        stream.Position = offset;
        stream.ReadExactly(buffer);
        return buffer;
    }

    private static ApkException Unsigned() => new(
        ApkProblem.NotSigned, "It has no v2 or v3 signature.");

    private static bool IsDebugCertificate(byte[] certificate)
    {
        try
        {
            using X509Certificate2 parsed = X509CertificateLoader.LoadCertificate(certificate);
            return parsed.Subject.Contains("CN=Android Debug", StringComparison.Ordinal);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
