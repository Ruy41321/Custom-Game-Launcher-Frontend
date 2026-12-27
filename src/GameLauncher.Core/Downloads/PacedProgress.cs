namespace GameLauncher.Core.Downloads;

/// <summary>
/// Progress for a page. Like <see cref="Progress{T}"/> it reports on the thread it was created
/// on, but never has more than one report waiting there, and rests after each. What arrives in
/// between is replaced by the newest, so the last report is always delivered.
///
/// A transfer reports every buffer, thousands of times. On Android the toolkit empties its queue
/// before it looks at the screen being touched, so posting each one leaves the launcher deaf
/// until the system offers to close it.
/// </summary>
public sealed class PacedProgress<T>(Action<T> handler, TimeProvider? time = null) : IProgress<T>
{
    /// <summary>Quick enough for a bar to look alive, and slow enough to read the numbers.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(200);

    private readonly SynchronizationContext _context =
        SynchronizationContext.Current ?? new SynchronizationContext();
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();

    private T _latest = default!;
    private bool _undelivered;
    private bool _busy;

    public void Report(T value)
    {
        lock (_gate)
        {
            _latest = value;
            _undelivered = true;
            if (_busy)
            {
                return;
            }

            _busy = true;
        }

        Post();
    }

    private void Post() => _context.Post(static self => ((PacedProgress<T>)self!).Deliver(), this);

    private void Deliver()
    {
        T value;
        lock (_gate)
        {
            value = _latest;
            _undelivered = false;
        }

        try
        {
            handler(value);
        }
        finally
        {
            _ = ContinueAfterRestAsync();
        }
    }

    private async Task ContinueAfterRestAsync()
    {
        await Task.Delay(Rest, _time).ConfigureAwait(false);

        lock (_gate)
        {
            if (!_undelivered)
            {
                _busy = false;
                return;
            }
        }

        Post();
    }
}
