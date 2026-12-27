using GameLauncher.Core.Android;
using GameLauncher.Core.Models;
using GameLauncher.Core.Publishing;

namespace GameLauncher.DevTool.Checks;

public enum FindingSeverity
{
    Warning,

    /// <summary>Stops an upload unless the developer says to go on.</summary>
    Error,
}

public sealed record Finding(FindingSeverity Severity, string Code, string Message);

public sealed record BuildReport
{
    public required string Directory { get; init; }

    public required string Executable { get; init; }

    public required GamePlatform Platform { get; init; }

    public int FileCount { get; init; }

    public long TotalBytes { get; init; }

    /// <summary>The engine it looks made with, or null.</summary>
    public string? Engine { get; init; }

    public AndroidPackage? Android { get; init; }

    public IReadOnlyList<Finding> Findings { get; init; } = [];

    public bool HasErrors => Findings.Any(finding => finding.Severity == FindingSeverity.Error);
}

/// <summary>
/// Looks at a build folder for the mistakes that upload perfectly and do not run. Reads names and
/// sizes, never contents, so it is quick on any size of build.
/// </summary>
public sealed class BuildCheck(IApkInspector apks)
{
    /// <summary>Below this a stray symbol file is not worth a sentence.</summary>
    public const long NotableSymbolBytes = 10 * 1024 * 1024;

    private static readonly string[] UnrealContent = [".pak", ".ucas", ".utoc"];

    private static readonly string[] SecretNames =
        [".env", "credentials.json", "id_rsa", "id_ed25519"];

    private static readonly string[] SecretExtensions = [".pem", ".pfx", ".p12", ".keystore", ".jks"];

    public async Task<BuildReport> RunAsync(
        string directory,
        string executable,
        GamePlatform platform,
        ServerCapabilities limits,
        CancellationToken cancellationToken = default)
    {
        BuildReport report = new()
        {
            Directory = directory,
            Executable = executable,
            Platform = platform,
        };

        if (!Directory.Exists(directory))
        {
            return report with
            {
                Findings = [Error("directory-missing", $"{directory} does not exist.")],
            };
        }

        return platform == GamePlatform.Android
            ? await CheckApkAsync(report, limits, cancellationToken).ConfigureAwait(false)
            : CheckFolder(report, limits);
    }

    private async Task<BuildReport> CheckApkAsync(
        BuildReport report, ServerCapabilities limits, CancellationToken cancellationToken)
    {
        FileInfo apk = new(Path.Combine(report.Directory, report.Executable));
        if (!apk.Exists)
        {
            return report with { Findings = [MissingExecutable(report)] };
        }

        List<Finding> findings = [];
        if (apk.Length > limits.Uploads.MaxBlobBytes)
        {
            findings.Add(TooLarge(report.Executable, apk.Length, limits));
        }

        AndroidPackage? package = null;
        try
        {
            ApkInfo info = await apks
                .InspectAsync(apk.FullName, cancellationToken)
                .ConfigureAwait(false);
            package = info.Package;
            if (info.SignedWithDebugKey)
            {
                findings.Add(Warning(
                    "debug-signed",
                    "The APK is signed with a debug key. Every later version has to be signed with "
                    + "the same one, and a debug key is easily lost."));
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            findings.Add(Error("apk-unreadable", $"The APK cannot be read: {exception.Message}"));
        }

        return report with
        {
            FileCount = 1,
            TotalBytes = apk.Length,
            Android = package,
            Findings = findings,
        };
    }

    private static BuildReport CheckFolder(BuildReport report, ServerCapabilities limits)
    {
        string root = Path.TrimEndingDirectorySeparator(report.Directory);
        List<(string Path, long Size)> files =
        [
            .. new DirectoryInfo(root)
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Select(file => (
                    Path.GetRelativePath(root, file.FullName).Replace('\\', '/'), file.Length)),
        ];

        if (files.Count == 0)
        {
            return report with { Findings = [Error("empty", "The folder has no files.")] };
        }

        List<Finding> findings = [];
        string executable = report.Executable.Replace('\\', '/');
        if (!files.Any(file => string.Equals(file.Path, executable, StringComparison.OrdinalIgnoreCase)))
        {
            findings.Add(MissingExecutable(report));
        }
        else if (report.Platform == GamePlatform.Windows
            && !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(Error(
                "not-an-exe", $"{executable} is not an .exe, and Windows would not start it."));
        }

        if (files.Count > limits.Manifest.MaxFiles)
        {
            findings.Add(Error(
                "too-many-files",
                $"{files.Count} files, and the server takes {limits.Manifest.MaxFiles}."));
        }

        foreach ((string path, long size) in files.Where(file => file.Size > limits.Uploads.MaxBlobBytes))
        {
            findings.Add(TooLarge(path, size, limits));
        }

        if (files
            .Select(file => ManifestPathRules.Reject(file.Path, limits.Manifest.MaxPathLength))
            .FirstOrDefault(reason => reason is not null) is { } rejected)
        {
            findings.Add(Error("invalid-path", rejected));
        }

        string? engine = EngineOf(root, files);
        CheckContent(engine, files, findings);
        CheckLeftovers(files, findings);

        return report with
        {
            FileCount = files.Count,
            TotalBytes = files.Sum(file => file.Size),
            Engine = engine,
            Findings = findings,
        };
    }

    /// <summary>
    /// The folder's own path counts too: pointing at <c>Binaries/Win64</c> is the mistake this
    /// looks for, and from inside it nothing says <c>Binaries</c> any more.
    /// </summary>
    private static string? EngineOf(string root, List<(string Path, long Size)> files)
    {
        string parent = Path.GetFileName(Path.GetDirectoryName(root) ?? string.Empty);
        bool insideBinaries = parent.Equals("Binaries", StringComparison.OrdinalIgnoreCase);

        bool unreal = insideBinaries || files.Any(file =>
        {
            string name = Path.GetFileName(file.Path);
            string stem = Path.GetFileNameWithoutExtension(file.Path);
            return ("/" + file.Path).Contains("/Binaries/Win64/", StringComparison.OrdinalIgnoreCase)
                || ("/" + file.Path).Contains("/Binaries/Linux/", StringComparison.OrdinalIgnoreCase)
                || file.Path.StartsWith("Engine/", StringComparison.OrdinalIgnoreCase)
                || stem.EndsWith("-Shipping", StringComparison.OrdinalIgnoreCase)
                || stem.EndsWith("-Win64-Test", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("UnrealEditor", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Manifest_UFSFiles", StringComparison.OrdinalIgnoreCase)
                || UnrealContent.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);
        });
        if (unreal)
        {
            return "Unreal";
        }

        return files.Any(file => file.Path.EndsWith("UnityPlayer.dll", StringComparison.OrdinalIgnoreCase)
                || file.Path.EndsWith("UnityPlayer.so", StringComparison.OrdinalIgnoreCase))
            ? "Unity"
            : null;
    }

    private static void CheckContent(
        string? engine, List<(string Path, long Size)> files, List<Finding> findings)
    {
        if (engine == "Unreal" && !files.Any(file =>
            UnrealContent.Contains(Path.GetExtension(file.Path), StringComparer.OrdinalIgnoreCase)))
        {
            findings.Add(Error(
                "unreal-content-missing",
                "This is an Unreal build with no .pak, .ucas or .utoc file: the program is here and "
                + "the game's content is not, so it would not start for anybody else. Point at the "
                + "packaged folder (the one that has Engine and the project's own folder), not at "
                + "Binaries/Win64."));
        }

        if (engine == "Unity" && !files.Any(file =>
            file.Path.Contains("_Data/", StringComparison.OrdinalIgnoreCase)))
        {
            findings.Add(Error(
                "unity-data-missing",
                "This is a Unity build with no _Data folder, so it would not start."));
        }
    }

    private static void CheckLeftovers(
        List<(string Path, long Size)> files, List<Finding> findings)
    {
        List<(string Path, long Size)> symbols =
        [
            .. files.Where(file =>
                Path.GetExtension(file.Path).Equals(".pdb", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(file.Path).Equals(".debug", StringComparison.OrdinalIgnoreCase)),
        ];
        long symbolBytes = symbols.Sum(file => file.Size);
        if (symbolBytes >= NotableSymbolBytes)
        {
            findings.Add(Warning(
                "debug-symbols",
                $"{symbols.Count} debug symbol file(s), {ByteSize.Format(symbolBytes)}, that every "
                + $"player would download for nothing: {Some(symbols)}. Keep them on your side: "
                + "they are what makes a crash report readable."));
        }

        List<(string Path, long Size)> notForShipping =
        [
            .. files.Where(file =>
                file.Path.Contains("DontShipItWithYourGame", StringComparison.OrdinalIgnoreCase)
                || file.Path.Contains("DoNotShip", StringComparison.OrdinalIgnoreCase)),
        ];
        if (notForShipping.Count > 0)
        {
            findings.Add(Warning(
                "not-for-shipping",
                $"{notForShipping.Count} file(s) the engine itself says not to ship: "
                + $"{Some(notForShipping)}."));
        }

        List<(string Path, long Size)> secrets =
        [
            .. files.Where(file =>
                SecretNames.Contains(Path.GetFileName(file.Path), StringComparer.OrdinalIgnoreCase)
                || SecretExtensions.Contains(
                    Path.GetExtension(file.Path), StringComparer.OrdinalIgnoreCase)),
        ];
        if (secrets.Count > 0)
        {
            findings.Add(Warning(
                "possible-secrets",
                $"File(s) that often hold keys or passwords, which every player would receive: "
                + $"{Some(secrets)}."));
        }

        if (files.Any(file => ("/" + file.Path).Contains("/.git/", StringComparison.Ordinal)))
        {
            findings.Add(Warning(
                "git-folder", "A .git folder, which would publish the whole history of the project."));
        }
    }

    private static string Some(List<(string Path, long Size)> files) =>
        string.Join(", ", files.OrderByDescending(file => file.Size).Take(3).Select(file => file.Path))
        + (files.Count > 3 ? ", ..." : string.Empty);

    private static Finding MissingExecutable(BuildReport report) => Error(
        "executable-missing", $"{report.Executable} is not in {report.Directory}.");

    private static Finding TooLarge(string path, long size, ServerCapabilities limits) => Error(
        "file-too-large",
        $"{path} is {ByteSize.Format(size)}, and the server takes files up to "
        + $"{ByteSize.Format(limits.Uploads.MaxBlobBytes)}.");

    private static Finding Error(string code, string message) =>
        new(FindingSeverity.Error, code, message);

    private static Finding Warning(string code, string message) =>
        new(FindingSeverity.Warning, code, message);
}
