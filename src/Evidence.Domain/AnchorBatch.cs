namespace Evidence.Domain;

public enum AnchorStatus
{
    /// <summary>Range reserved and root computed; the transaction has not been sent (or its result is unknown).</summary>
    Pending,

    /// <summary>The transaction was sent; waiting for the required confirmations.</summary>
    Submitted,

    /// <summary>The root is on-chain with enough confirmations.</summary>
    Confirmed,

    /// <summary>The last attempt failed. The worker keeps retrying: a batch is never skipped.</summary>
    Failed,
}

/// <summary>
/// A run of consecutive custody events whose Merkle root is (to be) written to the smart contract.
/// Events are immutable, so "which events are anchored" is expressed by the sequence ranges of the batches
/// rather than by a flag on the events.
/// </summary>
public sealed class AnchorBatch
{
    private AnchorBatch() { } // EF Core

    /// <summary>Strictly increasing batch id, also the on-chain batch id.</summary>
    public long Id { get; private set; }

    public long FromSequence { get; private set; }
    public long ToSequence { get; private set; }
    public Bytes32 MerkleRoot { get; private set; }
    public long ChainId { get; private set; }

    /// <summary>Contract the root is written to (lowercase <c>0x</c> address).</summary>
    public string ContractAddress { get; private set; } = string.Empty;

    public AnchorStatus Status { get; private set; }
    public string? TxHash { get; private set; }
    public long? BlockNumber { get; private set; }
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? SubmittedAt { get; private set; }
    public DateTimeOffset? ConfirmedAt { get; private set; }

    public long EventCount => ToSequence - FromSequence + 1;

    public bool Covers(long sequence) => sequence >= FromSequence && sequence <= ToSequence;

    public bool IsOpen => Status != AnchorStatus.Confirmed;

    /// <summary>Builds the batch for <paramref name="events"/> (consecutive, in order) and computes its root.</summary>
    public static AnchorBatch Create(
        long id, IReadOnlyList<CustodyEvent> events, long chainId, string contractAddress, DateTimeOffset now)
    {
        if (events.Count == 0)
        {
            throw new ArgumentException("A batch needs at least one event.", nameof(events));
        }

        for (var i = 1; i < events.Count; i++)
        {
            if (events[i].Sequence != events[i - 1].Sequence + 1)
            {
                throw new ArgumentException("Batch events must be consecutive.", nameof(events));
            }
        }

        return new AnchorBatch
        {
            Id = id,
            FromSequence = events[0].Sequence,
            ToSequence = events[^1].Sequence,
            MerkleRoot = BuildTree(events).Root,
            ChainId = chainId,
            ContractAddress = contractAddress.ToLowerInvariant(),
            Status = AnchorStatus.Pending,
            CreatedAt = now,
        };
    }

    /// <summary>The tree over <paramref name="events"/> using their stored hashes as leaves.</summary>
    public static MerkleTree BuildTree(IEnumerable<CustodyEvent> events) =>
        new(events.Select(e => MerkleTree.LeafOf(e.Hash)));

    public void MarkSubmitted(string txHash, DateTimeOffset now)
    {
        EnsureOpen();
        Status = AnchorStatus.Submitted;
        TxHash = txHash;
        SubmittedAt = now;
        Attempts++;
        LastError = null;
    }

    public void MarkConfirmed(string txHash, long blockNumber, DateTimeOffset now)
    {
        EnsureOpen();
        Status = AnchorStatus.Confirmed;
        TxHash = txHash;
        BlockNumber = blockNumber;
        ConfirmedAt = now;
        LastError = null;
    }

    /// <summary>Records a failed attempt. The batch stays open and is retried.</summary>
    public void MarkFailed(string error)
    {
        EnsureOpen();
        Status = AnchorStatus.Failed;
        Attempts++;
        LastError = error.Length > 1000 ? error[..1000] : error;
    }

    /// <summary>The transaction is lost (dropped, reverted): go back to <see cref="AnchorStatus.Pending"/> and resend.</summary>
    public void ResetToPending(string reason)
    {
        EnsureOpen();
        Status = AnchorStatus.Pending;
        TxHash = null;
        LastError = reason.Length > 1000 ? reason[..1000] : reason;
    }

    private void EnsureOpen()
    {
        if (Status == AnchorStatus.Confirmed)
        {
            throw new InvalidOperationException("A confirmed batch is final.");
        }
    }
}
