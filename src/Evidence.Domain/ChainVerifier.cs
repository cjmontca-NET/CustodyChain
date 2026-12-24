namespace Evidence.Domain;

/// <summary>Outcome of checking a stretch of the custody chain.</summary>
public sealed record ChainVerification(
    bool IsValid,
    long EventsChecked,
    long? FirstInvalidSequence,
    string? Reason);

public static class ChainFailure
{
    public const string SequenceGap = "SequenceGap";
    public const string PreviousHashMismatch = "PreviousHashMismatch";
    public const string HashMismatch = "HashMismatch";
}

/// <summary>
/// Incremental verifier: feed events in sequence order (possibly in batches) and it checks that
/// (1) sequence numbers are contiguous, (2) each event points at the hash of its predecessor and
/// (3) each stored hash matches the recomputed one.
/// <para>
/// A chain alone cannot reveal that the <em>latest</em> events were removed: that is what the
/// on-chain anchoring of phase 4 is for.
/// </para>
/// </summary>
public sealed class ChainVerifier
{
    private long _expectedSequence = 1;
    private Sha256Hash _expectedPreviousHash = Sha256Hash.Zero;
    private long _checked;
    private ChainVerification? _failure;

    /// <summary>Verifies a chain stretch that starts right after an already trusted event.</summary>
    public static ChainVerifier StartingAfter(long sequence, Sha256Hash hash) =>
        new() { _expectedSequence = sequence + 1, _expectedPreviousHash = hash };

    public static ChainVerification Verify(IEnumerable<CustodyEvent> events)
    {
        var verifier = new ChainVerifier();
        foreach (var e in events)
        {
            if (!verifier.Accept(e))
            {
                break;
            }
        }

        return verifier.Result;
    }

    public bool HasFailed => _failure is not null;

    public ChainVerification Result => _failure ?? new ChainVerification(true, _checked, null, null);

    /// <summary>Checks the next event. Returns false (and stops accepting) at the first problem.</summary>
    public bool Accept(CustodyEvent e)
    {
        if (_failure is not null)
        {
            return false;
        }

        if (e.Sequence != _expectedSequence)
        {
            return Fail(e.Sequence, ChainFailure.SequenceGap);
        }

        if (e.PreviousHash != _expectedPreviousHash)
        {
            return Fail(e.Sequence, ChainFailure.PreviousHashMismatch);
        }

        if (e.ComputeHash() != e.Hash)
        {
            return Fail(e.Sequence, ChainFailure.HashMismatch);
        }

        _checked++;
        _expectedSequence = e.Sequence + 1;
        _expectedPreviousHash = e.Hash;
        return true;
    }

    private bool Fail(long sequence, string reason)
    {
        _failure = new ChainVerification(false, _checked, sequence, reason);
        return false;
    }
}
