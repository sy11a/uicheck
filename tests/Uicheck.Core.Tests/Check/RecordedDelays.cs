using Uicheck.Core.Check;

namespace Uicheck.Core.Tests.Check;

// The waits of a check run, recorded and never slept.
internal sealed class RecordedDelays : ICheckDelay
{
    private readonly Lock _gate = new();
    private readonly List<TimeSpan> _spans = [];

    // The waits other than the pause between two ends of a busy host (250 ms): the backoffs.
    public IReadOnlyList<TimeSpan> Backoffs
    {
        get
        {
            lock (_gate)
            {
                return [.. _spans.Where(span => span != TimeSpan.FromMilliseconds(250))];
            }
        }
    }

    public Task DelayAsync(TimeSpan span, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _spans.Add(span);
        }

        return Task.CompletedTask;
    }
}
