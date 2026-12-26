using Evidence.Domain;

namespace Evidence.Application;

/// <summary>When to cut a batch and how long to wait: "every N minutes or every M events".</summary>
public sealed record AnchoringOptions
{
    /// <summary>A batch is cut as soon as this many events are waiting (M).</summary>
    public int MaxBatchEvents { get; init; } = 100;

    /// <summary>A batch is cut when the oldest waiting event is this old, however few events there are (N).</summary>
    public TimeSpan MaxBatchAge { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Blocks on top of (and including) the one with the transaction before a batch is <c>Confirmed</c>.</summary>
    public int RequiredConfirmations { get; init; } = 1;

    /// <summary>A submitted transaction unknown to the node for this long is considered lost and resent.</summary>
    public TimeSpan TransactionLostAfter { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Upper bound of batches created in one pass, so a long backlog cannot starve confirmations.</summary>
    public int MaxBatchesPerRun { get; init; } = 10;

    /// <summary>How long the worker sleeps when a pass found nothing to do.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Longest sleep while passes keep failing (the delay doubles from <see cref="PollInterval"/>).</summary>
    public TimeSpan MaxBackoff { get; init; } = TimeSpan.FromMinutes(1);
}

/// <summary>Chain and contract a batch is written to.</summary>
public sealed record AnchorTarget(long ChainId, string ContractAddress);

/// <summary>What the contract says about a batch (<c>getRoot</c>).</summary>
public sealed record OnChainBatch(Bytes32 Root, long FromSequence, long ToSequence, DateTimeOffset AnchoredAt);

public sealed record AnchorLocation(string TxHash, long BlockNumber);

public enum TransactionState
{
    /// <summary>The node does not know the transaction (not propagated yet, or dropped).</summary>
    Unknown,

    /// <summary>Known but not mined.</summary>
    Pending,

    /// <summary>Mined and failed.</summary>
    Reverted,

    /// <summary>Mined successfully.</summary>
    Included,
}

public sealed record TransactionStatus(
    TransactionState State, long? BlockNumber, long Confirmations, long? GasUsed);

/// <summary>Port to the blockchain (<c>EvidenceAnchor</c> contract). The adapter is built on Nethereum.</summary>
public interface IAnchorRegistry
{
    /// <summary>Chain and contract new batches go to. Throws <see cref="AnchorRegistryException"/> if there is none.</summary>
    Task<AnchorTarget> GetTargetAsync(CancellationToken ct);

    /// <summary>Makes sure a contract is deployed (development convenience, see <c>Blockchain:DeployIfMissing</c>).</summary>
    Task EnsureContractAsync(CancellationToken ct);

    /// <summary>The root stored on-chain for the batch, or null if the contract has none. Read-only.</summary>
    Task<OnChainBatch?> GetBatchAsync(AnchorBatch batch, CancellationToken ct);

    /// <summary>Sends the <c>anchor</c> transaction and returns its hash without waiting for it to be mined.</summary>
    Task<string> SubmitAsync(AnchorBatch batch, CancellationToken ct);

    Task<TransactionStatus> GetTransactionAsync(string txHash, CancellationToken ct);

    /// <summary>Finds the transaction that anchored the batch (from the <c>RootAnchored</c> log), if any.</summary>
    Task<AnchorLocation?> FindAnchorAsync(AnchorBatch batch, CancellationToken ct);
}

/// <summary>Counters the worker reports as metrics.</summary>
public sealed record AnchoringStats(long LatestSequence, long LastConfirmedSequence, DateTimeOffset? LastConfirmedAt);

/// <summary>Outbox of anchor batches.</summary>
public interface IAnchorBatches
{
    /// <summary>
    /// In one transaction (under a lock): takes the events after the last batch and, if a threshold is met,
    /// stores a <c>Pending</c> batch for them. Returns null when there is nothing to anchor yet.
    /// </summary>
    Task<AnchorBatch?> CreateNextAsync(
        AnchoringOptions options, AnchorTarget target, DateTimeOffset now, CancellationToken ct);

    /// <summary>Batches that are not <c>Confirmed</c>, in id order.</summary>
    Task<IReadOnlyList<AnchorBatch>> GetOpenAsync(CancellationToken ct);

    Task SaveAsync(AnchorBatch batch, CancellationToken ct);

    /// <summary>The batch whose range contains the sequence, or null.</summary>
    Task<AnchorBatch?> FindCoveringAsync(long sequence, CancellationToken ct);

    Task<AnchoringStats> GetStatsAsync(CancellationToken ct);
}

/// <summary>The blockchain could not be reached or is not configured.</summary>
public sealed class AnchorRegistryException(string message, Exception? inner = null) : Exception(message, inner);
