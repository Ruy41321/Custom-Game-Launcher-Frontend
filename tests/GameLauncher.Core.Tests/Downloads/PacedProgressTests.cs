using GameLauncher.Core.Downloads;

namespace GameLauncher.Core.Tests.Downloads;

public sealed class PacedProgressTests
{
    private readonly PageThread _page = new();
    private readonly HandTimer _time = new();
    private readonly List<int> _seen = [];

    // The freeze on the phone: every buffer of a download was one more thing waiting for the
    // page, and Android closes a launcher that does not get round to the finger on it.
    [Fact]
    public void AFloodOfReportsLeavesOneWaitingForThePage()
    {
        PacedProgress<int> progress = Create();

        for (int i = 1; i <= 10_000; i++)
        {
            progress.Report(i);
        }

        Assert.Equal(1, _page.Waiting);
        _page.Run();
        Assert.Equal([10_000], _seen);
    }

    [Fact]
    public void ThePageRestsBetweenTwoReports()
    {
        PacedProgress<int> progress = Create();
        progress.Report(1);
        _page.Run();

        progress.Report(2);
        progress.Report(3);
        Assert.Equal(0, _page.Waiting);

        _time.Fire();
        _page.Run();
        Assert.Equal([1, 3], _seen);
        Assert.Equal(PacedProgress<int>.Rest, _time.Asked);
    }

    [Fact]
    public void AReportAfterAQuietSpellGoesStraightThrough()
    {
        PacedProgress<int> progress = Create();
        progress.Report(1);
        _page.Run();
        _time.Fire();
        Assert.Equal(0, _page.Waiting);

        progress.Report(2);
        _page.Run();
        Assert.Equal([1, 2], _seen);
    }

    private PacedProgress<int> Create()
    {
        SynchronizationContext? before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_page);
        try
        {
            return new PacedProgress<int>(_seen.Add, _time);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
    }

    private sealed class PageThread : SynchronizationContext
    {
        private readonly Queue<Action> _posted = new();

        public int Waiting => _posted.Count;

        public override void Post(SendOrPostCallback d, object? state) =>
            _posted.Enqueue(() => d(state));

        public void Run()
        {
            while (_posted.TryDequeue(out Action? next))
            {
                next();
            }
        }
    }

    /// <summary>Holds the one timer that is running until the test lets it go off.</summary>
    private sealed class HandTimer : TimeProvider
    {
        private Action? _pending;

        public TimeSpan Asked { get; private set; }

        public override ITimer CreateTimer(
            TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Asked = dueTime;
            _pending = () => callback(state);
            return new Stub();
        }

        /// <summary>With no context, so what waits for the timer runs before this returns.</summary>
        public void Fire()
        {
            SynchronizationContext? before = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                Interlocked.Exchange(ref _pending, null)?.Invoke();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(before);
            }
        }

        private sealed class Stub : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
