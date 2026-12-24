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

    public async Task<ChainVerification> VerifyChainAsync(CancellationToken ct)
    {
        var verifier = new ChainVerifier();
        long after = 0;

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
