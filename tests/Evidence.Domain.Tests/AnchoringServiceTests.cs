using Evidence.Application;
using Evidence.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace Evidence.Domain.Tests;

internal sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>In-memory outbox. Events are a pre-chained list; batches are cut like the PostgreSQL implementation.</summary>
internal sealed class FakeAnchorBatches(List<CustodyEvent> events) : IAnchorBatches
{
    public List<AnchorBatch> Batches { get; } = [];
    public int Saves { get; private set; }

    public Task<AnchorBatch?> CreateNextAsync(AnchoringOptions options, AnchorTarget target, DateTimeOffset now, CancellationToken ct)
    {
        var after = Batches.Count == 0 ? 0 : Batches.Max(b => b.ToSequence);
        var waiting = events.Where(e => e.Sequence > after).OrderBy(e => e.Sequence).Take(options.MaxBatchEvents).ToList();
        if (waiting.Count == 0 || (waiting.Count < options.MaxBatchEvents && now - waiting[0].OccurredAt < options.MaxBatchAge))
        {
            return Task.FromResult<AnchorBatch?>(null);
        }

        var batch = AnchorBatch.Create(Batches.Count + 1, waiting, target.ChainId, target.ContractAddress, now);
        Batches.Add(batch);
        return Task.FromResult<AnchorBatch?>(batch);
    }

    public Task<IReadOnlyList<AnchorBatch>> GetOpenAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AnchorBatch>>(Batches.Where(b => b.IsOpen).OrderBy(b => b.Id).ToList());

    public Task SaveAsync(AnchorBatch batch, CancellationToken ct) { Saves++; return Task.CompletedTask; }

    public Task<AnchorBatch?> FindCoveringAsync(long sequence, CancellationToken ct) =>
        Task.FromResult(Batches.FirstOrDefault(b => b.Covers(sequence)));

    public Task<AnchoringStats> GetStatsAsync(CancellationToken ct)
    {
        var confirmed = Batches.Where(b => b.Status == AnchorStatus.Confirmed).OrderBy(b => b.Id).LastOrDefault();
        return Task.FromResult(new AnchoringStats(events.Count == 0 ? 0 : events.Max(e => e.Sequence), confirmed?.ToSequence ?? 0, confirmed?.ConfirmedAt));
    }
}

/// <summary>A scriptable blockchain: roots live in a dictionary, transactions have a state the test controls.</summary>
internal sealed class FakeAnchorRegistry : IAnchorRegistry
{
    public Dictionary<long, OnChainBatch> Chain { get; } = [];
    public Dictionary<string, TransactionStatus> Transactions { get; } = [];
    public List<long> Submitted { get; } = [];
    public Exception? SubmitFails { get; set; }
    public TransactionState NextState { get; set; } = TransactionState.Included;
    public long Confirmations { get; set; } = 1;
    private int _tx;

    public Task<AnchorTarget> GetTargetAsync(CancellationToken ct) => Task.FromResult(new AnchorTarget(31337, "0xabc"));
    public Task EnsureContractAsync(CancellationToken ct) => Task.CompletedTask;

    public Task<OnChainBatch?> GetBatchAsync(AnchorBatch batch, CancellationToken ct) =>
        Task.FromResult(Chain.GetValueOrDefault(batch.Id));

    public Task<string> SubmitAsync(AnchorBatch batch, CancellationToken ct)
    {
        if (SubmitFails is not null)
        {
            throw SubmitFails;
        }

        Submitted.Add(batch.Id);
        var hash = $"0x{++_tx:x64}";
        if (NextState == TransactionState.Included)
        {
            Chain[batch.Id] = new OnChainBatch(batch.MerkleRoot, batch.FromSequence, batch.ToSequence, DateTimeOffset.UnixEpoch);
        }

        Transactions[hash] = new TransactionStatus(NextState, NextState is TransactionState.Included or TransactionState.Reverted ? 100 + _tx : null, Confirmations, 50_000);
        return Task.FromResult(hash);
    }

    public Task<TransactionStatus> GetTransactionAsync(string txHash, CancellationToken ct) =>
        Task.FromResult(Transactions.GetValueOrDefault(txHash) ?? new TransactionStatus(TransactionState.Unknown, null, 0, null));

    public Task<AnchorLocation?> FindAnchorAsync(AnchorBatch batch, CancellationToken ct)
    {
        var tx = $"0x{9000 + batch.Id:x64}";
        Transactions[tx] = new TransactionStatus(TransactionState.Included, 7, 3, 40_000);
        return Task.FromResult<AnchorLocation?>(new AnchorLocation(tx, 7));
    }
}

public class AnchoringServiceTests
{
    private static readonly DateTimeOffset T0 = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed record Rig(
        AnchoringService Service, FakeAnchorBatches Batches, FakeAnchorRegistry Registry, ManualClock Clock, List<CustodyEvent> Events);

    private static Rig Create(int eventCount, AnchoringOptions? options = null)
    {
        var clock = new ManualClock(T0.AddMinutes(1));
        var events = new List<CustodyEvent>();
        CustodyEvent? previous = null;
        for (var i = 0; i < eventCount; i++)
        {
            var e = CustodyEvent.Draft(Guid.NewGuid(), null, "ana", CustodyAction.Registered, T0);
            e.Chain(previous);
            previous = e;
            events.Add(e);
        }

        var batches = new FakeAnchorBatches(events);
        var registry = new FakeAnchorRegistry();
        var service = new AnchoringService(
            batches, registry, options ?? new AnchoringOptions { MaxBatchEvents = 5, MaxBatchAge = TimeSpan.FromMinutes(5) },
            new AnchoringMetrics(clock), clock, NullLogger<AnchoringService>.Instance);
        return new Rig(service, batches, registry, clock, events);
    }

    [Fact]
    public async Task Waits_below_both_thresholds()
    {
        var rig = Create(3); // fewer than M=5 events, only one minute old (< N=5 minutes)

        var run = await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, run.BatchesCreated);
        Assert.Empty(rig.Registry.Submitted);
    }

    [Fact]
    public async Task Cuts_a_batch_when_M_events_are_waiting()
    {
        var rig = Create(5);

        var run = await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, run.BatchesCreated);
        Assert.Equal(1, run.BatchesConfirmed);
        var batch = Assert.Single(rig.Batches.Batches);
        Assert.Equal((1, 5), (batch.FromSequence, batch.ToSequence));
        Assert.Equal(AnchorStatus.Confirmed, batch.Status);
        Assert.Equal(AnchorBatch.BuildTree(rig.Events).Root, rig.Registry.Chain[1].Root);
    }

    [Fact]
    public async Task Cuts_a_small_batch_once_the_oldest_event_is_N_minutes_old()
    {
        var rig = Create(2);
        rig.Clock.Advance(TimeSpan.FromMinutes(5));

        var run = await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, run.BatchesConfirmed);
        Assert.Equal(2, rig.Batches.Batches[0].EventCount);
    }

    [Fact]
    public async Task A_backlog_is_split_into_consecutive_batches_in_id_order()
    {
        var rig = Create(12);

        await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal([1L, 2L], rig.Registry.Submitted); // 5 + 5, the last 2 events keep waiting
        Assert.Equal([(1L, 5L), (6L, 10L)], rig.Batches.Batches.Select(b => (b.FromSequence, b.ToSequence)));
    }

    [Fact]
    public async Task Waits_for_the_required_confirmations_before_confirming()
    {
        var rig = Create(5, new AnchoringOptions { MaxBatchEvents = 5, RequiredConfirmations = 3 });
        rig.Registry.Confirmations = 1;

        var first = await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, first.BatchesConfirmed);
        Assert.Equal(AnchorStatus.Submitted, rig.Batches.Batches[0].Status);

        rig.Registry.Transactions[rig.Batches.Batches[0].TxHash!] = new TransactionStatus(TransactionState.Included, 100, 3, 50_000);
        var second = await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, second.BatchesConfirmed);
        Assert.Single(rig.Registry.Submitted); // never resubmitted while waiting
    }

    [Fact]
    public async Task A_submit_error_fails_the_batch_stops_the_pass_and_is_retried_later()
    {
        var rig = Create(10);
        rig.Registry.SubmitFails = new InvalidOperationException("node down");

        var run = await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, run.Failures);
        var batch = Assert.Single(rig.Batches.Batches); // batch 2 must not be cut while batch 1 is stuck
        Assert.Equal(AnchorStatus.Failed, batch.Status);
        Assert.Equal("node down", batch.LastError);

        rig.Registry.SubmitFails = null;
        var retry = await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, retry.Failures);
        Assert.Equal(AnchorStatus.Confirmed, rig.Batches.Batches[0].Status);
        Assert.Equal([1L, 2L], rig.Registry.Submitted);
    }

    [Fact]
    public async Task Never_sends_twice_when_the_root_is_already_on_chain_after_a_crash()
    {
        var rig = Create(5);
        // Crash window: the batch is Pending in the database and the root is already in the contract.
        var batch = (await rig.Batches.CreateNextAsync(
            new AnchoringOptions { MaxBatchEvents = 5 }, new AnchorTarget(31337, "0xabc"), rig.Clock.GetUtcNow(), TestContext.Current.CancellationToken))!;
        rig.Registry.Chain[batch.Id] = new OnChainBatch(batch.MerkleRoot, batch.FromSequence, batch.ToSequence, DateTimeOffset.UnixEpoch);

        var run = await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Empty(rig.Registry.Submitted);
        Assert.Equal(1, run.BatchesConfirmed);
        Assert.Equal(AnchorStatus.Confirmed, batch.Status);
        Assert.Equal($"0x{9001:x64}", batch.TxHash);
        Assert.Equal(7, batch.BlockNumber);
    }

    [Fact]
    public async Task A_different_root_already_on_chain_is_never_overwritten_and_needs_a_human()
    {
        var rig = Create(5);
        var batch = (await rig.Batches.CreateNextAsync(
            new AnchoringOptions { MaxBatchEvents = 5 }, new AnchorTarget(31337, "0xabc"), rig.Clock.GetUtcNow(), TestContext.Current.CancellationToken))!;
        rig.Registry.Chain[batch.Id] = new OnChainBatch(Bytes32.Parse("0x" + new string('a', 64)), 1, 5, DateTimeOffset.UnixEpoch);

        var run = await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, run.Failures);
        Assert.Empty(rig.Registry.Submitted);
        Assert.Equal(AnchorStatus.Failed, batch.Status);
        Assert.Contains("already holds a different root", batch.LastError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reverted_transaction_is_retried_on_the_next_pass()
    {
        var rig = Create(5);
        rig.Registry.NextState = TransactionState.Reverted;
        var first = await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, first.Failures);
        Assert.Equal(AnchorStatus.Failed, rig.Batches.Batches[0].Status);

        rig.Registry.NextState = TransactionState.Included;
        var second = await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, second.BatchesConfirmed);
        Assert.Equal(2, rig.Registry.Submitted.Count);
    }

    [Fact]
    public async Task A_transaction_unknown_to_the_node_is_resent_only_after_the_grace_period()
    {
        var rig = Create(5, new AnchoringOptions { MaxBatchEvents = 5, TransactionLostAfter = TimeSpan.FromMinutes(2) });
        rig.Registry.NextState = TransactionState.Unknown; // accepted, then vanished

        await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);
        Assert.Equal(AnchorStatus.Submitted, rig.Batches.Batches[0].Status);

        rig.Clock.Advance(TimeSpan.FromMinutes(1));
        await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);
        Assert.Equal(AnchorStatus.Submitted, rig.Batches.Batches[0].Status); // still within the grace period
        Assert.Single(rig.Registry.Submitted);

        rig.Clock.Advance(TimeSpan.FromMinutes(2));
        rig.Registry.NextState = TransactionState.Included;
        await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken); // reset to Pending
        await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken); // resend + confirm

        Assert.Equal(AnchorStatus.Confirmed, rig.Batches.Batches[0].Status);
        Assert.Equal(2, rig.Registry.Submitted.Count);
    }

    [Fact]
    public async Task Persists_the_transaction_hash_before_waiting_for_confirmation()
    {
        var rig = Create(5);
        rig.Registry.NextState = TransactionState.Pending;

        await rig.Service.RunOnceAsync(TestContext.Current.CancellationToken);

        var batch = rig.Batches.Batches[0];
        Assert.Equal(AnchorStatus.Submitted, batch.Status);
        Assert.NotNull(batch.TxHash);
        Assert.Equal(1, rig.Batches.Saves); // the Submitted state (with the hash) was saved right away
    }
}
