using Evidence.Application;
using Evidence.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Evidence.Infrastructure.Persistence;

internal sealed class CaseFileRepository(EvidenceDbContext db) : ICaseFileRepository
{
    private const string UniqueViolation = PostgresErrorCodes.UniqueViolation;

    public async Task<CaseFileReference> NextReferenceAsync(int year, CancellationToken ct)
    {
        var number = await db.Database
            .SqlQuery<long>($"SELECT nextval('case_file_reference_seq') AS \"Value\"")
            .SingleAsync(ct);
        return CaseFileReference.Create(year, number);
    }

    public void Add(CaseFile caseFile) => db.CaseFiles.Add(caseFile);

    public Task<CaseFile?> GetAsync(Guid id, CancellationToken ct) =>
        db.CaseFiles.Include(c => c.Items).SingleOrDefaultAsync(c => c.Id == id, ct);

    public async Task<IReadOnlyList<CaseFileSummary>> ListAsync(int limit, CancellationToken ct) =>
        await db.CaseFiles.AsNoTracking()
            .OrderByDescending(c => c.CreatedAt)
            .Take(limit)
            .Select(c => new CaseFileSummary(c.Id, c.Reference.Value, c.Title, c.Status, c.CreatedBy, c.CreatedAt, c.Items.Count))
            .ToListAsync(ct);

    public Task<EvidenceItem?> GetEvidenceItemAsync(Guid id, CancellationToken ct) =>
        db.EvidenceItems.SingleOrDefaultAsync(i => i.Id == id, ct);

    public async Task<IReadOnlyList<EvidenceItem>> FindEvidenceByHashAsync(Sha256Hash hash, int limit, CancellationToken ct) =>
        await db.EvidenceItems.AsNoTracking()
            .Where(i => i.Sha256 == hash)
            .OrderBy(i => i.UploadedAt)
            .Take(limit)
            .ToListAsync(ct);

    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConcurrencyConflictException();
        }
    }

    public async Task SaveChangesAsync(CaseFile caseFile, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConcurrencyConflictException();
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: UniqueViolation, ConstraintName: { } name }
            && name.Contains("sha256", StringComparison.OrdinalIgnoreCase))
        {
            // Two concurrent uploads of the same file: the unique index is the final arbiter.
            var hash = caseFile.Items.Last().Sha256;
            throw new DuplicateEvidenceException(caseFile.Reference.Value, hash);
        }
    }
}
