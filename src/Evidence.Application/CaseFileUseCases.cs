using Evidence.Domain;

namespace Evidence.Application;

public sealed class CaseFileUseCases(ICaseFileRepository repository, ICustodyLog custodyLog, TimeProvider clock)
{
    public async Task<CaseFile> CreateAsync(string title, string actor, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var reference = await repository.NextReferenceAsync(now.Year, ct);
        var caseFile = CaseFile.Create(reference, title, actor, now);
        repository.Add(caseFile);
        await repository.SaveChangesAsync(caseFile, ct);
        return caseFile;
    }

    public Task<IReadOnlyList<CaseFileSummary>> ListAsync(int limit, CancellationToken ct) =>
        repository.ListAsync(Math.Clamp(limit, 1, 200), ct);

    public async Task<CaseFile> GetAsync(Guid id, CancellationToken ct) =>
        await repository.GetAsync(id, ct) ?? throw new CaseFileNotFoundException(id);

    /// <summary>Seals the case file (business rule 3) and records a case-level <c>Sealed</c> event.</summary>
    public async Task<CaseFile> SealAsync(Guid id, string actor, CancellationToken ct)
    {
        var caseFile = await GetAsync(id, ct);
        caseFile.Seal();
        custodyLog.Record(CustodyEvent.Draft(
            caseFile.Id, evidenceItemId: null, actor, CustodyAction.Sealed, clock.GetUtcNow(),
            new Dictionary<string, string>
            {
                ["evidenceCount"] = caseFile.Items.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["reference"] = caseFile.Reference.Value,
            }));
        await repository.SaveChangesAsync(caseFile, ct);
        return caseFile;
    }
}
