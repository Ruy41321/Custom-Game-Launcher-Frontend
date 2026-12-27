using System.Globalization;
using GameLauncher.Core.Models;

namespace GameLauncher.DevTool.Operations;

/// <summary>The sentences every operation shares, so that a build is described one way.</summary>
internal static class Describe
{
    public static string Name<T>(T value)
        where T : struct, Enum => value.ToString().ToLowerInvariant();

    public static string Size(long bytes) => ByteSize.Format(bytes, CultureInfo.InvariantCulture);

    public static string Build(GameBuild build) =>
        $"{Name(build.Platform)} {Name(build.Architecture)}"
        + (build.Name.Length > 0 ? $" \"{build.Name}\"" : string.Empty)
        + build.Status switch
        {
            BuildStatus.Ready => $", {build.FileCount} files, {Size(build.TotalSizeBytes)}",
            _ when build.ReplacesBuildId is not null => ", unfinished replacement",
            _ => ", unfinished upload",
        };

    public static string Version(GameVersion version) =>
        version.Published ? $"{version.Semver} (published)" : $"{version.Semver} (draft)";

    public static IReadOnlyList<GameBuild> BuildsOf(GameDetail detail, GameVersion version) =>
        [.. detail.Builds.Where(build => build.VersionId == version.Id)];

    public static IReadOnlyList<GameBuild> ReadyBuildsOf(GameDetail detail, GameVersion version) =>
        [.. BuildsOf(detail, version).Where(build => build.Status == BuildStatus.Ready)];

    /// <summary>Who a published version reaches, which depends on the game and not on it.</summary>
    public static string Audience(Game game) => game.Visibility switch
    {
        GameVisibility.Public => "The game is public: everyone gets it.",
        GameVisibility.Unlisted => "The game is unlisted: everyone who has its link gets it.",
        _ => "The game is a draft: nobody but you sees it until the game itself is made visible.",
    };

    /// <summary>
    /// What a player on each platform is offered, by the rule the launcher itself uses: the newest
    /// finished build of a published version.
    /// </summary>
    public static IEnumerable<(GamePlatform Platform, GameBuild? Build, GameVersion? Version)> Offered(
        GameDetail detail) =>
        detail.Builds
            .Select(build => build.Platform)
            .Distinct()
            .Order()
            .Select(platform =>
            {
                GameBuild? build = detail.BuildFor(platform, BuildArchitecture.X64);
                return (platform, build, build is null
                    ? null
                    : detail.Versions.First(version => version.Id == build.VersionId));
            });

    /// <summary>
    /// The launcher offers the newest build, and not the highest version number. So a version whose
    /// build was uploaded before one that is already out would be published to nobody.
    /// </summary>
    public static IEnumerable<string> OvershadowedBy(GameDetail detail, GameVersion version)
    {
        GameDetail after = detail with
        {
            Versions =
            [
                .. detail.Versions.Select(other =>
                    other.Id == version.Id ? other with { Published = true } : other),
            ],
        };
        foreach (GameBuild build in ReadyBuildsOf(detail, version))
        {
            if (after.BuildFor(build.Platform, build.Architecture) is { } offered
                && offered.VersionId != version.Id)
            {
                yield return $"Warning: {Name(build.Platform)} players keep getting "
                    + $"{VersionOf(after, offered)}, because its build was uploaded after this one. "
                    + "Upload this build again with replace to put it first.";
            }
        }
    }

    public static GameDetail Without(GameDetail detail, GameVersion version) => detail with
    {
        Versions = [.. detail.Versions.Where(other => other.Id != version.Id)],
        Builds = [.. detail.Builds.Where(build => build.VersionId != version.Id)],
    };

    /// <summary>What players are left with once a version is gone, platform by platform.</summary>
    public static IEnumerable<string> AfterLosing(GameDetail detail, GameVersion version)
    {
        if (!version.Published)
        {
            yield return "It is a draft, so nothing changes for players.";
            yield break;
        }

        GameDetail after = Without(detail, version);
        foreach (GameBuild build in ReadyBuildsOf(detail, version))
        {
            string platform = Name(build.Platform);
            if (detail.BuildFor(build.Platform, build.Architecture)?.Id != build.Id)
            {
                yield return $"{platform}: players already have a newer build, so nothing changes.";
                continue;
            }

            GameBuild? next = after.BuildFor(build.Platform, build.Architecture);
            if (next is null)
            {
                yield return $"{platform}: there is no other published build, so the game cannot be "
                    + "installed any more. Copies already installed keep working.";
            }
            else if (build.Platform == GamePlatform.Android)
            {
                yield return $"android: new installs get {VersionOf(after, next)}. Phones that already "
                    + $"have {version.Semver} keep it, because Android refuses to go back: they need "
                    + "a new version with a higher versionCode.";
            }
            else
            {
                yield return $"{platform}: players go back to {VersionOf(after, next)}, and the "
                    + "launcher offers it to those who already updated.";
            }
        }
    }

    private static string VersionOf(GameDetail detail, GameBuild build) =>
        detail.Versions.First(version => version.Id == build.VersionId).Semver;
}
