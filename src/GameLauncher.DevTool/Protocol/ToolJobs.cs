using GameLauncher.Core.Publishing;
using GameLauncher.DevTool.Cli;
using GameLauncher.DevTool.Operations;

namespace GameLauncher.DevTool.Protocol;

/// <summary>
/// Uploads that outlast a call. An assistant's client gives up on a call after a minute or two, and
/// a build takes longer than that, so a slow one becomes a job that is asked about.
/// </summary>
internal sealed class ToolJobs(CancellationToken stopping)
{
    /// <summary>How long a call waits before it answers "still going".</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(45);

    private readonly Lock _lock = new();
    private readonly List<Job> _jobs = [];

    public Job Start(string title, Func<IProgress<PublishProgress>, CancellationToken, Task<OperationResult>> work)
    {
        lock (_lock)
        {
            // Two uploads of one build would trip over each other, and nobody needs two at once.
            if (_jobs.FirstOrDefault(job => !job.Work.IsCompleted) is { } running)
            {
                throw new ToolException(
                    ExitCode.Refused,
                    $"{running.Title} is still going, as {running.Id}. Follow it with job_status.");
            }

            Job started = new() { Id = $"job-{_jobs.Count + 1}", Title = title };
            started.Work = Task.Run(() => work(started, stopping), stopping);
            _jobs.Add(started);
            return started;
        }
    }

    public Job Find(string id)
    {
        lock (_lock)
        {
            return _jobs.FirstOrDefault(job => job.Id == id) ?? throw new ToolException(
                ExitCode.NotFound,
                $"There is no {id}. Jobs end with this server: if it was restarted, run the upload "
                + "again and it goes on from where it was.");
        }
    }

    internal sealed class Job : IProgress<PublishProgress>
    {
        private volatile PublishProgress _latest = new();

        public required string Id { get; init; }

        public required string Title { get; init; }

        public Task<OperationResult> Work { get; set; } = null!;

        public string Progress => ProgressLine.Text(_latest);

        public void Report(PublishProgress value) => _latest = value;

        public async Task<bool> WaitAsync(TimeSpan patience, CancellationToken cancellationToken)
        {
            Task first = await Task
                .WhenAny(Work, Task.Delay(patience, cancellationToken)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return first == Work;
        }
    }
}
