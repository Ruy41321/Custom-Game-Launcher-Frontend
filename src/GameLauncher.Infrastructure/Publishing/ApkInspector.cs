using GameLauncher.Core.Android;

namespace GameLauncher.Infrastructure.Publishing;

public sealed class ApkInspector : IApkInspector
{
    public Task<ApkInfo> InspectAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                try
                {
                    using FileStream file = File.OpenRead(path);
                    return ApkReader.Read(file);
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException)
                {
                    throw new ApkException(
                        ApkProblem.NotAnApk,
                        $"{Path.GetFileName(path)} could not be read.",
                        exception);
                }
            },
            cancellationToken);
}
