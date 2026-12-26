using Evidence.Application;
using Evidence.Domain;

namespace Evidence.Domain.Tests;

internal sealed class FakeRepository(CaseFile? caseFile) : ICaseFileRepository
{
    public int Saves { get; private set; }
    public Task<CaseFileReference> NextReferenceAsync(int year, CancellationToken ct) =>
        Task.FromResult(CaseFileReference.Create(year, 1));
    public void Add(CaseFile c) { }
    public Task<CaseFile?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult(caseFile);
    public Task<IReadOnlyList<CaseFileSummary>> ListAsync(int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CaseFileSummary>>([]);
    public Task<EvidenceItem?> GetEvidenceItemAsync(Guid id, CancellationToken ct) =>
        Task.FromResult(caseFile?.Items.SingleOrDefault(i => i.Id == id));
    public Task<IReadOnlyList<EvidenceItem>> FindEvidenceByHashAsync(Sha256Hash hash, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<EvidenceItem>>(caseFile?.Items.Where(i => i.Sha256 == hash).Take(limit).ToList() ?? []);
    public Task SaveChangesAsync(CaseFile c, CancellationToken ct) => SaveChangesAsync(ct);
    public Task SaveChangesAsync(CancellationToken ct) { Saves++; return Task.CompletedTask; }
}

internal sealed class FakeStorage(Sha256Hash hash) : IEvidenceStorage
{
    public List<string> Deleted { get; } = [];
    public int Opened { get; private set; }
    public Task<StoredBlob> StoreAsync(string container, Stream content, CancellationToken ct) =>
        Task.FromResult(new StoredBlob(hash, 42));
    public Task<bool> ExistsAsync(string container, string blobName, CancellationToken ct) => Task.FromResult(true);
    public Task<Stream> OpenReadAsync(string container, string blobName, CancellationToken ct)
    {
        Opened++;
        return Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));
    }
    public Task DeleteAsync(string container, string blobName, CancellationToken ct)
    {
        Deleted.Add(blobName);
        return Task.CompletedTask;
    }
}

internal sealed class FakeCustodyLog : ICustodyLog
{
    public List<CustodyEvent> Recorded { get; } = [];
    public void Record(CustodyEvent draft) => Recorded.Add(draft);
    public Task<IReadOnlyList<CustodyEvent>> ListForEvidenceAsync(Guid evidenceItemId, Guid caseFileId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CustodyEvent>>(Recorded);
    public Task<ChainVerification> VerifyChainAsync(CancellationToken ct) =>
        Task.FromResult(new ChainVerification(true, Recorded.Count, null, null));
    public Task<ChainVerification> VerifyChainFromAsync(long fromSequence, CancellationToken ct) =>
        Task.FromResult(new ChainVerification(true, Recorded.Count, null, null));
    public Task<IReadOnlyList<CustodyEvent>> ListRangeAsync(long fromSequence, long toSequence, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CustodyEvent>>(Recorded.Where(e => e.Sequence >= fromSequence && e.Sequence <= toSequence).ToList());
}
