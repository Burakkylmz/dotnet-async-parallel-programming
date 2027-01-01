// Counts outgoing carrier calls. It observes concurrency; it does not limit it.
// The lock is never held across an await.
public sealed class CarrierCallMetrics
{
    private readonly Lock _sync = new();
    private int _active, _started, _peak;

    public void Start()
    {
        lock (_sync)
        {
            _started++;
            _peak = Math.Max(_peak, ++_active);
        }
    }

    public void Finish()
    {
        lock (_sync) _active--;
    }

    public MetricsSnapshot Read()
    {
        lock (_sync) return new(_started, _active, _peak);
    }

    // Returns false while calls are active.
    public bool TryReset()
    {
        lock (_sync)
        {
            if (_active != 0) return false;
            _started = _peak = 0;
            return true;
        }
    }
}

public sealed record MetricsSnapshot(int StartedCalls, int ActiveCalls, int PeakActiveCalls);
