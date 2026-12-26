using Evidence.Application;
using Evidence.Domain;
using Microsoft.EntityFrameworkCore;

namespace Evidence.Infrastructure.Persistence;

/// <summary>
/// Shares the request's DbContext with the other repositories, so a proposal and the custody events that go with it
/// are written by the same <c>SaveChangesAsync</c>, in one transaction.
/// </summary>
internal sealed class ProposalRepository(EvidenceDbContext db) : IProposalRepository
{
    public void Add(AnalysisProposal proposal) => db.AnalysisProposals.Add(proposal);

    public Task<AnalysisProposal?> GetAsync(Guid id, CancellationToken ct) =>
        db.AnalysisProposals.SingleOrDefaultAsync(p => p.Id == id, ct);

    public async Task<IReadOnlyList<AnalysisProposal>> ListForEvidenceAsync(Guid evidenceItemId, CancellationToken ct) =>
        await db.AnalysisProposals.Where(p => p.EvidenceItemId == evidenceItemId)
            .OrderBy(p => p.ProposedAt).ThenBy(p => p.Kind).ToListAsync(ct);

    public async Task<IReadOnlyList<InboxProposal>> ListInboxAsync(int limit, CancellationToken ct) =>
        await (from p in db.AnalysisProposals.AsNoTracking()
               where p.Status == ProposalStatus.Pending
               join i in db.EvidenceItems on p.EvidenceItemId equals i.Id
               join c in db.CaseFiles on p.CaseFileId equals c.Id
               orderby p.ProposedAt, p.Kind
               select new InboxProposal(p, i.OriginalFileName, c.Reference.Value, c.Title))
            .Take(limit).ToListAsync(ct);

    public async Task<IReadOnlyList<AnalysisProposal>> ListPendingAsync(Guid evidenceItemId, CancellationToken ct) =>
        await db.AnalysisProposals.Where(p => p.EvidenceItemId == evidenceItemId && p.Status == ProposalStatus.Pending)
            .ToListAsync(ct);
}
