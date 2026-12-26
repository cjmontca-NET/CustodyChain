using System.Diagnostics.Metrics;

namespace Evidence.Application;

/// <summary>
/// Metrics of the anchoring worker (meter <see cref="MeterName"/>): batches anchored, events still waiting,
/// age of the last confirmed anchor and gas spent.
/// </summary>
public sealed class AnchoringMetrics : IDisposable
{
    public const string MeterName = "CustodyChain.Anchoring";

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _batchesAnchored;
    private readonly Counter<long> _batchesFailed;
    private readonly Counter<long> _gasUsed;
    private readonly TimeProvider _clock;
    private long _pendingEvents;
    private long _lastAnchoredAtUnix;

    public AnchoringMetrics(TimeProvider clock)
    {
        _clock = clock;
        _batchesAnchored = _meter.CreateCounter<long>("custodychain.anchor.batches_anchored", "{batch}", "Batches confirmed on-chain");
        _batchesFailed = _meter.CreateCounter<long>("custodychain.anchor.batches_failed", "{attempt}", "Failed anchoring attempts");
        _gasUsed = _meter.CreateCounter<long>("custodychain.anchor.gas_used", "{gas}", "Gas used by confirmed anchor transactions");
        _meter.CreateObservableGauge("custodychain.anchor.pending_events", () => Interlocked.Read(ref _pendingEvents), "{event}", "Custody events not yet confirmed on-chain");
        _meter.CreateObservableGauge("custodychain.anchor.last_anchor_age", ObserveLastAnchorAge, "s", "Seconds since the last confirmed anchor");
    }

    public void BatchAnchored(long? gasUsed)
    {
        _batchesAnchored.Add(1);
        if (gasUsed is > 0)
        {
            _gasUsed.Add(gasUsed.Value);
        }
    }

    public void AttemptFailed() => _batchesFailed.Add(1);

    public void Observe(AnchoringStats stats)
    {
        Interlocked.Exchange(ref _pendingEvents, Math.Max(0, stats.LatestSequence - stats.LastConfirmedSequence));
        if (stats.LastConfirmedAt is { } at)
        {
            Interlocked.Exchange(ref _lastAnchoredAtUnix, at.ToUnixTimeSeconds());
        }
    }

    private IEnumerable<Measurement<double>> ObserveLastAnchorAge()
    {
        var at = Interlocked.Read(ref _lastAnchoredAtUnix);
        if (at > 0)
        {
            yield return new Measurement<double>(_clock.GetUtcNow().ToUnixTimeSeconds() - at);
        }
    }

    public void Dispose() => _meter.Dispose();
}
