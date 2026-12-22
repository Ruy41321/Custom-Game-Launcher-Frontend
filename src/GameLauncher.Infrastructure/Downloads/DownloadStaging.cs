using GameLauncher.Core.Platform;
using Microsoft.Extensions.Logging;

namespace GameLauncher.Infrastructure.Downloads;

/// <summary>Where a download waits until it is installed, on the desktop and on a phone alike.</summary>
internal sealed class DownloadStaging(IPathProvider paths, ILogger logger)
{
    /// <summary>
    /// How long staging survives without being touched. Long enough that a download
    /// interrupted over a weekend still resumes for nothing, short enough that an abandoned
    /// one does not sit on a disk forever.
    /// </summary>
    private static readonly TimeSpan AbandonedStagingAge = TimeSpan.FromDays(7);

    /// <summary>
    /// Staging for a download nobody came back for. Swept by age rather than emptied, because
    /// a partly fetched build is what makes resuming cheap — throwing it away at every start
    /// would turn an interrupted download into a full one.
    /// </summary>
    public long Sweep(DateTimeOffset now)
    {
        string root = paths.DownloadStagingDirectory;
        if (!Directory.Exists(root))
        {
            return 0;
        }

        long reclaimed = 0;

        foreach (string directory in Directory.EnumerateDirectories(root))
        {
            try
            {
                if (now - NewestWriteUtc(directory) < AbandonedStagingAge)
                {
                    continue;
                }

                long size = SizeOf(directory);
                Directory.Delete(directory, recursive: true);
                reclaimed += size;
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                // Scratch space that will not go is not worth failing a startup over.
                logger.LogWarning(exception, "Could not sweep staging at {Directory}", directory);
            }
        }

        return reclaimed;
    }

    private static DateTimeOffset NewestWriteUtc(string directory)
    {
        DateTimeOffset newest = Directory.GetLastWriteTimeUtc(directory);

        foreach (string path in Directory.EnumerateFiles(
            directory, "*", SearchOption.AllDirectories))
        {
            DateTimeOffset written = File.GetLastWriteTimeUtc(path);
            if (written > newest)
            {
                newest = written;
            }
        }

        return newest;
    }

    public void Discard(string buildId)
    {
        string directory = InstallPaths.StagingForBuild(
            paths.DownloadStagingDirectory, buildId);

        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            // Staging is scratch space. Failing an install that has already succeeded because
            // its leftovers could not be swept would be the wrong trade.
            logger.LogWarning(exception, "Could not clear staging at {Directory}", directory);
        }
    }

    public static long SizeOf(string directory) =>
        Directory.Exists(directory)
            ? Directory
                .EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Sum(path => new FileInfo(path).Length)
            : 0;
}
