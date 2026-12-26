using Evidence.Application;
using Evidence.Domain;
using Microsoft.EntityFrameworkCore;

namespace Evidence.Infrastructure.Persistence;

internal sealed class CustodyLog(EvidenceDbContext db) : ICustodyLog
{
    private const int VerificationBatchSize = 1000;

    public void Record(CustodyEvent draft) => db.StageCustodyEvent(draft);

    public async Task<IReadOnlyList<CustodyEvent>> ListForEvidenceAsync(
        Guid evidenceItemId, Guid caseFileId, CancellationToken ct) =>
        await db.CustodyEvents.AsNoTracking()
            .Where(e => e.EvidenceItemId == evidenceItemId
                        || (e.EvidenceItemId == null && e.CaseFileId == caseFileId))
            .OrderBy(e => e.Sequence)
            .ToListAsync(ct);

    public Task<ChainVerification> VerifyChainAsync(CancellationToken ct) =>
        VerifyAsync(new ChainVerifier(), 0, ct);

    public async Task<ChainVerification> VerifyChainFromAsync(long fromSequence, CancellationToken ct)
    {
        var start = await db.CustodyEvents.AsNoTracking().SingleOrDefaultAsync(e => e.Sequence == fromSequence, ct);
        if (start is null)
        {
            return new ChainVerification(false, 0, fromSequence, ChainFailure.SequenceGap);
        }

        // The first event's own PreviousHash is the starting point: integrity is proven from this event onwards.
        return await VerifyAsync(ChainVerifier.StartingAfter(fromSequence - 1, start.PreviousHash), fromSequence - 1, ct);
    }

    public async Task<IReadOnlyList<CustodyEvent>> ListRangeAsync(long fromSequence, long toSequence, CancellationToken ct) =>
        await db.CustodyEvents.AsNoTracking()
            .Where(e => e.Sequence >= fromSequence && e.Sequence <= toSequence)
            .OrderBy(e => e.Sequence)
            .ToListAsync(ct);

    private async Task<ChainVerification> VerifyAsync(ChainVerifier verifier, long after, CancellationToken ct)
    {
        while (!verifier.HasFailed)
        {
            // Keyset pagination: constant memory however long the chain is.
            var batch = await db.CustodyEvents.AsNoTracking()
                .Where(e => e.Sequence > after)
                .OrderBy(e => e.Sequence)
                .Take(VerificationBatchSize)
                .ToListAsync(ct);

            if (batch.Count == 0)
            {
                break;
            }

            foreach (var e in batch)
            {
                if (!verifier.Accept(e))
                {
                    break;
                }
            }

            after = batch[^1].Sequence;
        }

        return verifier.Result;
    }
}
