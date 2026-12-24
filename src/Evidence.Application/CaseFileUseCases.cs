using Evidence.Domain;

namespace Evidence.Application;

public sealed class CaseFileUseCases(ICaseFileRepository repository, TimeProvider clock)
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

    public async Task<CaseFile> GetAsync(Guid id, CancellationToken ct) =>
        await repository.GetAsync(id, ct) ?? throw new CaseFileNotFoundException(id);
}
