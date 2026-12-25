using GameLauncher.Core.Api;
using GameLauncher.Core.Models;
using GameLauncher.Core.Publishing;
using GameLauncher.DevTool.Checks;

namespace GameLauncher.DevTool.Operations;

/// <summary>Versions, builds, and the four shortcuts most releases need.</summary>
internal static class BuildOperations
{
    private static readonly Parameter Game =
        new("game", ParameterKind.Text, "The game's slug or id.") { Required = true, FromProject = true };

    private static readonly Parameter Version =
        new("version", ParameterKind.Text, "The version's number, like 1.2.0.") { Required = true };

    private static readonly Parameter Stage =
        new("stage", ParameterKind.Text, "A label on the version. It does not limit who gets it.")
        {
            Choices = ["demo", "alpha", "beta", "release"],
        };

    private static readonly Parameter[] ReleaseNotes =
    [
        new("notes", ParameterKind.Text, "What changed, for players."),
        new("notes-file", ParameterKind.Path, "The same, read from a file."),
    ];

    private static readonly Parameter Platform =
        new("platform", ParameterKind.Text, "What the build runs on. Windows when absent.")
        {
            Choices = ["windows", "linux", "macos", "android"],
            FromProject = true,
        };

    private static readonly Parameter[] Folder =
    [
        new("directory", ParameterKind.Path, "The finished build, exactly as it should be installed.")
        {
            Required = true,
            FromProject = true,
        },
        new("executable", ParameterKind.Text, "What starts the game, relative to the directory. The APK, for Android.")
        {
            Required = true,
            FromProject = true,
        },
        Platform,
        new("architecture", ParameterKind.Text, "x64 when absent.")
        {
            Choices = ["x64", "arm64"],
            FromProject = true,
        },
    ];

    private static readonly Parameter[] Upload =
    [
        .. Folder,
        new("name", ParameterKind.Text, "A label for the build, seen by its publisher."),
        new("launch-args", ParameterKind.Text, "Arguments the game is started with.") { FromProject = true },
        new("replace", ParameterKind.Flag,
            "Take the place of the build already there, once this one is complete."),
        new("ignore-problems", ParameterKind.Flag,
            "Upload although the check found an error. Only when the developer has said so."),
    ];

    public static IEnumerable<Operation> All() => [.. Shortcuts(), .. Versions(), .. Builds()];

    // --- shortcuts -------------------------------------------------------------------------

    private static IEnumerable<Operation> Shortcuts()
    {
        yield return new Operation
        {
            Verb = "check",
            Summary = "Look at a build folder for mistakes, without uploading anything.",
            ReadOnly = true,
            Scopes = [],
            Parameters = Folder,
            Run = async (context, cancellationToken) =>
            {
                BuildReport report = await CheckAsync(context, cancellationToken).ConfigureAwait(false);
                return new OperationResult(ReportText(report), report)
                {
                    ExitCode = report.HasErrors ? ExitCode.CheckFailed : ExitCode.Success,
                };
            },
        };

        yield return new Operation
        {
            Verb = "publish",
            Summary = "Check a build folder and upload it to a version, creating the version as a draft "
                + "when it does not exist. Players see nothing until the version is published. On a "
                + "draft that already has a build for the platform, the new one takes its place.",
            Scopes = [TokenScopes.Read, TokenScopes.UploadBuilds],
            Slow = true,
            Parameters =
            [
                Game, Version, .. Upload, Stage, .. ReleaseNotes,
                new("go-live", ParameterKind.Flag, "Publish the version as well, when the upload is complete.")
                {
                    CommandLineOnly = true,
                },
            ],
            Plan = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameVersion? version = OperationContext.FindVersion(detail, context.Required("version"));
                bool goLive = context.Flag("go-live");
                if (goLive && !(await context.Services.Tokens.DescribeAsync(cancellationToken)
                    .ConfigureAwait(false)).Allows(TokenScopes.PublishVersions))
                {
                    throw new ToolException(
                        ExitCode.NotAllowed,
                        $"This token may upload and not publish: it lacks {TokenScopes.PublishVersions}. "
                        + "Leave go-live out to upload a draft.");
                }

                if (version is { Published: true })
                {
                    return await LiveUploadPlanAsync(context, detail, version, cancellationToken)
                        .ConfigureAwait(false);
                }

                if (!goLive)
                {
                    return null;
                }

                BuildReport report = await CheckedAsync(context, cancellationToken).ConfigureAwait(false);
                return new OperationPlan(
                    $"{detail.Game.Title} {context.Required("version")} is uploaded and published.",
                    [
                        $"{Describe.Name(report.Platform)} build from {report.Directory}: "
                            + $"{report.FileCount} files, {Describe.Size(report.TotalBytes)}",
                        Describe.Audience(detail.Game),
                        .. report.Findings.Select(FindingText),
                    ]);
            },
            Run = PublishAsync,
        };

        yield return new Operation
        {
            Verb = "status",
            Summary = "What players get now on each platform, what is still a draft, and what this token may do.",
            ReadOnly = true,
            Parameters = [Game with { Required = false }],
            Run = async (context, cancellationToken) =>
            {
                TokenDescription token = await context.Services.Tokens
                    .DescribeAsync(cancellationToken).ConfigureAwait(false);
                List<string> lines =
                [
                    $"Token \"{token.Name}\" of {token.Account.DisplayName}: "
                        + string.Join(", ", token.Scopes),
                    "Games: " + (token.AllGames
                        ? "all"
                        : string.Join(", ", token.Games.Select(game => game.Title))),
                    $"Expires {token.ExpiresAt:yyyy-MM-dd}. Space used: "
                        + $"{Describe.Size(token.Account.UploadUsedBytes)} of "
                        + $"{Describe.Size(token.Account.UploadQuotaBytes)}.",
                ];

                string? name = context.Text("game") ?? context.Project.Game;
                if (name is null)
                {
                    return new OperationResult(string.Join('\n', lines), new { token });
                }

                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                var offered = Describe.Offered(detail)
                    .Select(item => new
                    {
                        platform = Describe.Name(item.Platform),
                        version = item.Version?.Semver,
                        buildId = item.Build?.Id,
                    })
                    .ToList();
                lines.Add(string.Empty);
                lines.Add(PageOperations.Overview(detail));
                lines.Add(Describe.Audience(detail.Game));
                lines.AddRange(offered.Select(item => item.version is null
                    ? $"{item.platform}: nothing published"
                    : $"{item.platform}: players get {item.version}"));
                return new OperationResult(string.Join('\n', lines), new { token, game = detail, offered });
            },
        };

        yield return new Operation
        {
            Verb = "rollback",
            Summary = "Withdraw the version players are getting, so that they go back to the one before. "
                + "PCs go back by themselves. Android phones that already updated cannot.",
            Scopes = [TokenScopes.Read, TokenScopes.PublishVersions],
            Parameters =
            [
                Game,
                new("version", ParameterKind.Text, "The version to withdraw. The one players get when absent."),
                Platform,
            ],
            Plan = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                return WithdrawPlan(detail, VersionToRollBack(context, detail));
            },
            Run = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                return await SetPublishedAsync(
                    context, detail, VersionToRollBack(context, detail), false, cancellationToken)
                    .ConfigureAwait(false);
            },
        };
    }

    private static async Task<OperationResult> PublishAsync(
        OperationContext context, CancellationToken cancellationToken)
    {
        BuildReport report = await CheckedAsync(context, cancellationToken).ConfigureAwait(false);
        GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
        string semver = context.Required("version");
        string? notes = await context.TextOrFileAsync("notes", cancellationToken).ConfigureAwait(false);
        BuildStage? stage = context.Choice<BuildStage>("stage");

        GameVersion? version = OperationContext.FindVersion(detail, semver);
        bool created = version is null;
        if (version is null)
        {
            version = await context.Services.Publishing.CreateVersionAsync(
                detail.Game.Id,
                new CreateVersionRequest
                {
                    Semver = semver,
                    Stage = stage ?? BuildStage.Release,
                    ReleaseNotes = notes,
                },
                cancellationToken).ConfigureAwait(false);
        }
        else if (notes is not null || stage is not null)
        {
            version = await context.Services.Publishing.UpdateVersionAsync(
                detail.Game.Id,
                version.Id,
                new VersionChanges { Stage = stage, ReleaseNotes = notes },
                cancellationToken).ConfigureAwait(false);
        }

        PublishResult result = await UploadAsync(
            context, detail, version, report, replace: context.Flag("replace") || !version.Published,
            cancellationToken).ConfigureAwait(false);

        if (context.Flag("go-live") && !version.Published)
        {
            version = await context.Services.Publishing.UpdateVersionAsync(
                detail.Game.Id, version.Id, new VersionChanges { Published = true }, cancellationToken)
                .ConfigureAwait(false);
        }

        string outcome = version.Published
            ? $"{detail.Game.Title} {version.Semver} is published. {Describe.Audience(detail.Game)}"
            : $"{detail.Game.Title} {version.Semver} is a draft: players see nothing yet. "
                + "Publish it with `version publish`.";
        return new OperationResult(
            $"{UploadText(result)}\n{outcome}{WarningsText(report)}",
            new
            {
                game = detail.Game.Slug,
                version,
                versionCreated = created,
                build = result.Build,
                result.UploadedBytes,
                result.BlobsUploaded,
                result.BlobsAlreadyPresent,
                report.Findings,
            });
    }

    // --- versions --------------------------------------------------------------------------

    private static IEnumerable<Operation> Versions()
    {
        yield return new Operation
        {
            Group = "version",
            Verb = "list",
            Summary = "A game's versions, drafts included, and the builds under each.",
            ReadOnly = true,
            Parameters = [Game],
            Run = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                return new OperationResult(
                    detail.Versions.Count == 0
                        ? "No versions."
                        : string.Join('\n', detail.Versions.Select(version =>
                            $"{Describe.Version(version)}, {Describe.Name(version.Stage)}: "
                            + string.Join("; ", Describe.BuildsOf(detail, version)
                                .Select(Describe.Build).DefaultIfEmpty("no builds")))),
                    new { detail.Versions, detail.Builds });
            },
        };

        yield return new Operation
        {
            Group = "version",
            Verb = "create",
            Summary = "Create a version as a draft.",
            Scopes = [TokenScopes.Read, TokenScopes.UploadBuilds],
            Parameters = [Game, Version, Stage, .. ReleaseNotes],
            Run = async (context, cancellationToken) =>
            {
                GameVersion version = await context.Services.Publishing.CreateVersionAsync(
                    context.GameName,
                    new CreateVersionRequest
                    {
                        Semver = context.Required("version"),
                        Stage = context.Choice<BuildStage>("stage") ?? BuildStage.Release,
                        ReleaseNotes = await context.TextOrFileAsync("notes", cancellationToken)
                            .ConfigureAwait(false),
                    },
                    cancellationToken).ConfigureAwait(false);
                return new OperationResult($"Version {version.Semver} created as a draft.", version);
            },
        };

        yield return new Operation
        {
            Group = "version",
            Verb = "edit",
            Summary = "Change a version's label or release notes. A published version also needs the "
                + "publish scope.",
            AnyScopeOf = [TokenScopes.UploadBuilds, TokenScopes.PublishVersions],
            Parameters = [Game, Version, Stage, .. ReleaseNotes],
            Run = async (context, cancellationToken) =>
            {
                VersionChanges changes = new()
                {
                    Stage = context.Choice<BuildStage>("stage"),
                    ReleaseNotes = await context.TextOrFileAsync("notes", cancellationToken)
                        .ConfigureAwait(false),
                };
                if (changes == new VersionChanges())
                {
                    throw new ToolException(ExitCode.Usage, "Nothing to change: give stage or notes.");
                }

                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameVersion version = await context.Services.Publishing.UpdateVersionAsync(
                    detail.Game.Id, context.Version(detail).Id, changes, cancellationToken)
                    .ConfigureAwait(false);
                return new OperationResult($"Version {version.Semver} updated.", version);
            },
        };

        yield return new Operation
        {
            Group = "version",
            Verb = "publish",
            Summary = "Publish a version: it reaches everyone who can see the game.",
            Scopes = [TokenScopes.Read, TokenScopes.PublishVersions],
            Parameters = [Game, Version],
            Plan = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameVersion version = context.Version(detail);
                if (version.Published)
                {
                    return null;
                }

                IReadOnlyList<GameBuild> ready = Describe.ReadyBuildsOf(detail, version);
                return new OperationPlan(
                    $"{detail.Game.Title} {version.Semver} is published.",
                    [
                        .. ready.Select(Describe.Build).DefaultIfEmpty(
                            "It has no finished build, so there is nothing for players to install."),
                        .. Describe.OvershadowedBy(detail, version),
                        Describe.Audience(detail.Game),
                        version.ReleaseNotes.Length > 0
                            ? "Release notes: " + version.ReleaseNotes
                            : "It has no release notes.",
                    ]);
            },
            Run = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                return await SetPublishedAsync(
                    context, detail, context.Version(detail), true, cancellationToken)
                    .ConfigureAwait(false);
            },
        };

        yield return new Operation
        {
            Group = "version",
            Verb = "withdraw",
            Summary = "Turn a published version back into a draft. PCs that have it go back to the version "
                + "before; Android phones cannot.",
            Scopes = [TokenScopes.Read, TokenScopes.PublishVersions],
            Parameters = [Game, Version],
            Plan = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameVersion version = context.Version(detail);
                return version.Published ? WithdrawPlan(detail, version) : null;
            },
            Run = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                return await SetPublishedAsync(
                    context, detail, context.Version(detail), false, cancellationToken)
                    .ConfigureAwait(false);
            },
        };

        yield return new Operation
        {
            Group = "version",
            Verb = "delete",
            Summary = "Delete a version and every build under it. There is no way back.",
            Scopes = [TokenScopes.Read, TokenScopes.Delete],
            Parameters = [Game, Version],
            Plan = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameVersion version = context.Version(detail);
                return new OperationPlan(
                    $"{detail.Game.Title} {Describe.Version(version)} is deleted for good.",
                    [
                        .. Describe.BuildsOf(detail, version)
                            .Select(build => "Goes with it: " + Describe.Build(build))
                            .DefaultIfEmpty("It has no builds."),
                        .. Describe.AfterLosing(detail, version),
                    ]);
            },
            Run = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameVersion version = context.Version(detail);
                await context.Services.Publishing
                    .DeleteVersionAsync(detail.Game.Id, version.Id, cancellationToken).ConfigureAwait(false);
                return new OperationResult(
                    $"{detail.Game.Title} {version.Semver} deleted.", new { deleted = version.Id });
            },
        };
    }

    private static OperationPlan WithdrawPlan(GameDetail detail, GameVersion version) => new(
        $"{detail.Game.Title} {version.Semver} is withdrawn: it becomes a draft again.",
        [.. Describe.AfterLosing(detail, version), "Nothing is deleted, and it can be published again."]);

    private static async Task<OperationResult> SetPublishedAsync(
        OperationContext context,
        GameDetail detail,
        GameVersion version,
        bool published,
        CancellationToken cancellationToken)
    {
        List<string> consequences = published || !version.Published
            ? []
            : [.. Describe.AfterLosing(detail, version)];
        GameVersion changed = await context.Services.Publishing.UpdateVersionAsync(
            detail.Game.Id, version.Id, new VersionChanges { Published = published }, cancellationToken)
            .ConfigureAwait(false);
        return new OperationResult(
            published
                ? $"{detail.Game.Title} {changed.Semver} is published. {Describe.Audience(detail.Game)}"
                : string.Join('\n', [$"{detail.Game.Title} {changed.Semver} is a draft again.", .. consequences]),
            changed);
    }

    private static GameVersion VersionToRollBack(OperationContext context, GameDetail detail)
    {
        if (context.Has("version"))
        {
            GameVersion named = context.Version(detail);
            return named.Published
                ? named
                : throw new ToolException(ExitCode.Refused, $"{named.Semver} is not published.");
        }

        GamePlatform? platform = context.Choice<GamePlatform>("platform") ?? context.Project.Platform;
        List<GameVersion> current =
        [
            .. Describe.Offered(detail)
                .Where(item => platform is null || item.Platform == platform)
                .Select(item => item.Version)
                .OfType<GameVersion>()
                .DistinctBy(version => version.Id),
        ];
        return current.Count switch
        {
            1 => current[0],
            0 => throw new ToolException(ExitCode.Refused, "Players have no published build to go back from."),
            _ => throw new ToolException(
                ExitCode.Usage,
                "Players get different versions on different platforms ("
                + string.Join(", ", current.Select(version => version.Semver)) + "). Say which version."),
        };
    }

    // --- builds ----------------------------------------------------------------------------

    private static IEnumerable<Operation> Builds()
    {
        yield return new Operation
        {
            Group = "build",
            Verb = "list",
            Summary = "A game's builds, unfinished ones included, with their ids.",
            ReadOnly = true,
            Parameters = [Game, Version with { Required = false }],
            Run = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                IReadOnlyList<GameBuild> builds = context.Has("version")
                    ? Describe.BuildsOf(detail, context.Version(detail))
                    : detail.Builds;
                return new OperationResult(
                    builds.Count == 0
                        ? "No builds."
                        : string.Join('\n', builds.Select(build =>
                            $"{build.Id}  {VersionOf(detail, build)}  {Describe.Build(build)}")),
                    builds);
            },
        };

        yield return new Operation
        {
            Group = "build",
            Verb = "upload",
            Summary = "Upload a build folder to a version that exists. On a draft players see nothing. An "
                + "upload that was interrupted goes on from where it was.",
            Scopes = [TokenScopes.Read, TokenScopes.UploadBuilds],
            Slow = true,
            Parameters = [Game, Version, .. Upload],
            Plan = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameVersion version = context.Version(detail);
                return version.Published
                    ? await LiveUploadPlanAsync(context, detail, version, cancellationToken)
                        .ConfigureAwait(false)
                    : null;
            },
            Run = async (context, cancellationToken) =>
            {
                BuildReport report = await CheckedAsync(context, cancellationToken).ConfigureAwait(false);
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameVersion version = context.Version(detail);
                PublishResult result = await UploadAsync(
                    context, detail, version, report, context.Flag("replace"), cancellationToken)
                    .ConfigureAwait(false);
                return new OperationResult(
                    UploadText(result) + (version.Published
                        ? "\nThe version is published, so players get it now."
                        : "\nThe version is a draft, so players see nothing yet.") + WarningsText(report),
                    result);
            },
        };

        yield return new Operation
        {
            Group = "build",
            Verb = "delete",
            Summary = "Delete one build. To put another in its place, upload with replace: that leaves no gap.",
            // Giving up an unfinished one takes the upload scope, and the server tells them apart.
            AnyScopeOf = [TokenScopes.Delete, TokenScopes.UploadBuilds],
            Parameters =
            [
                Game, new("id", ParameterKind.Text, "The build's id, from `build list`.") { Required = true },
            ],
            Plan = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameBuild build = BuildOf(context, detail);
                GameVersion version = detail.Versions.First(item => item.Id == build.VersionId);
                return new OperationPlan(
                    $"A build of {detail.Game.Title} {Describe.Version(version)} is deleted for good.",
                    [
                        Describe.Build(build),
                        .. build.Status == BuildStatus.Ready
                            ? Describe.AfterLosing(
                                detail with
                                {
                                    // The version stays: only what this one build gave is lost.
                                    Builds =
                                    [
                                        .. detail.Builds.Where(other =>
                                            other.Id == build.Id || other.VersionId != version.Id),
                                    ],
                                },
                                version)
                            : ["It was never finished, so nobody has it."],
                    ]);
            },
            Run = async (context, cancellationToken) =>
            {
                GameDetail detail = await context.GameAsync(cancellationToken).ConfigureAwait(false);
                GameBuild build = BuildOf(context, detail);
                await context.Services.Publishing.DeleteBuildAsync(build.Id, cancellationToken)
                    .ConfigureAwait(false);
                return new OperationResult("Build deleted.", new { deleted = build.Id });
            },
        };
    }

    private static GameBuild BuildOf(OperationContext context, GameDetail detail) =>
        detail.Builds.FirstOrDefault(build => build.Id == context.Required("id"))
        ?? throw new ToolException(
            ExitCode.NotFound, $"{detail.Game.Title} has no build {context.Text("id")}.");

    private static string VersionOf(GameDetail detail, GameBuild build) =>
        detail.Versions.FirstOrDefault(version => version.Id == build.VersionId)?.Semver ?? "?";

    // --- the upload every path shares ------------------------------------------------------

    private static async Task<OperationPlan> LiveUploadPlanAsync(
        OperationContext context,
        GameDetail detail,
        GameVersion version,
        CancellationToken cancellationToken)
    {
        BuildReport report = await CheckedAsync(context, cancellationToken).ConfigureAwait(false);
        GameBuild? current = CurrentBuild(context, detail, version, report);
        if (current is not null && !context.Flag("replace"))
        {
            throw AlreadyThere(version, report);
        }

        return new OperationPlan(
            $"{detail.Game.Title} {version.Semver} is already published, so this build reaches players "
            + "as soon as it is uploaded.",
            [
                $"New: {Describe.Name(report.Platform)}, {report.FileCount} files, "
                    + Describe.Size(report.TotalBytes),
                current is null
                    ? "It is the first build for that platform."
                    : $"It replaces {Describe.Build(current)}, which is deleted when the new one is ready.",
                Describe.Audience(detail.Game),
                .. report.Findings.Select(FindingText),
            ]);
    }

    private static async Task<PublishResult> UploadAsync(
        OperationContext context,
        GameDetail detail,
        GameVersion version,
        BuildReport report,
        bool replace,
        CancellationToken cancellationToken)
    {
        BuildArchitecture architecture = Architecture(context);
        GameBuild? current = CurrentBuild(context, detail, version, report);
        GameBuild? unfinished = Describe.BuildsOf(detail, version).FirstOrDefault(build =>
            build.Platform == report.Platform
            && build.Architecture == architecture
            && build.Status == BuildStatus.Uploading);

        if (current is not null)
        {
            if (!replace)
            {
                throw AlreadyThere(version, report);
            }

            ServerCapabilities server = await context.Services.Capabilities
                .GetAsync(cancellationToken).ConfigureAwait(false);
            if (!server.Builds.Replace)
            {
                throw new ToolException(
                    ExitCode.Refused, "This server cannot replace a build. It has to be updated first.");
            }
        }

        return await context.Services.Builds.PublishAsync(
            new PublishRequest
            {
                GameIdOrSlug = detail.Game.Id,
                VersionId = version.Id,
                // The server finds an unfinished replacement by itself.
                UnfinishedBuildId = current is null ? unfinished?.Id : null,
                Replace = current is not null,
                Platform = report.Platform,
                Architecture = architecture,
                Name = context.Text("name"),
                Directory = report.Directory,
                Entrypoint = report.Executable,
                LaunchArgs = context.Text("launch-args") ?? context.Project.LaunchArgs,
            },
            context.Progress,
            cancellationToken).ConfigureAwait(false);
    }

    private static GameBuild? CurrentBuild(
        OperationContext context, GameDetail detail, GameVersion version, BuildReport report) =>
        Describe.ReadyBuildsOf(detail, version).FirstOrDefault(build =>
            build.Platform == report.Platform && build.Architecture == Architecture(context));

    private static ToolException AlreadyThere(GameVersion version, BuildReport report) => new(
        ExitCode.Refused,
        $"{version.Semver} already has a {Describe.Name(report.Platform)} build. Use replace to put this "
        + "one in its place.");

    private static BuildArchitecture Architecture(OperationContext context) =>
        context.Choice<BuildArchitecture>("architecture")
        ?? context.Project.Architecture
        ?? BuildArchitecture.X64;

    private static async Task<BuildReport> CheckAsync(
        OperationContext context, CancellationToken cancellationToken)
    {
        string directory = context.FullPath(context.Required("directory", context.Project.Directory));
        string executable = context.Required("executable", context.Project.Executable).Replace('\\', '/');
        return await context.Services.Check.RunAsync(
            directory,
            executable,
            context.Choice<GamePlatform>("platform") ?? context.Project.Platform ?? GamePlatform.Windows,
            await LimitsAsync(context, cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A folder can be looked at offline: the server only sharpens two of the limits.</summary>
    private static async Task<ServerCapabilities> LimitsAsync(
        OperationContext context, CancellationToken cancellationToken)
    {
        try
        {
            return await context.Services.Capabilities.GetAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ApiException)
        {
            return ServerCapabilities.Fallback;
        }
    }

    private static async Task<BuildReport> CheckedAsync(
        OperationContext context, CancellationToken cancellationToken)
    {
        BuildReport report = await CheckAsync(context, cancellationToken).ConfigureAwait(false);
        return report.HasErrors && !context.Flag("ignore-problems")
            ? throw new ToolException(ExitCode.CheckFailed, ReportText(report))
            : report;
    }

    private static string ReportText(BuildReport report)
    {
        string head = $"{report.Directory}: {report.FileCount} files, {Describe.Size(report.TotalBytes)}, "
            + $"{Describe.Name(report.Platform)}"
            + (report.Engine is null ? string.Empty : $", looks like {report.Engine}")
            + (report.Android is null
                ? string.Empty
                : $", {report.Android.PackageName} versionCode {report.Android.VersionCode}");
        return report.Findings.Count == 0
            ? head + "\nNo problems found."
            : string.Join('\n', [head, .. report.Findings.Select(FindingText)]);
    }

    private static string FindingText(Finding finding) =>
        $"{(finding.Severity == FindingSeverity.Error ? "ERROR" : "Warning")}: {finding.Message}";

    private static string WarningsText(BuildReport report) =>
        string.Concat(report.Findings.Select(finding => "\n" + FindingText(finding)));

    private static string UploadText(PublishResult result) =>
        $"Uploaded {Describe.Build(result.Build)}. {Describe.Size(result.UploadedBytes)} travelled; "
        + $"{result.BlobsAlreadyPresent} file(s) were already on the server.";
}
