using Evidence.Application;
using Evidence.Domain;

namespace Evidence.Domain.Tests;

public class UploadEvidenceUseCaseTests
{
    private static readonly Sha256Hash Hash = Sha256Hash.Parse(new string('c', 64));

    private sealed class FakeRepository(CaseFile? caseFile) : ICaseFileRepository
    {
        public int Saves { get; private set; }
        public Task<CaseFileReference> NextReferenceAsync(int year, CancellationToken ct) =>
            Task.FromResult(CaseFileReference.Create(year, 1));
        public void Add(CaseFile c) { }
        public Task<CaseFile?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult(caseFile);
        public Task SaveChangesAsync(CaseFile c, CancellationToken ct) { Saves++; return Task.CompletedTask; }
    }

    private sealed class FakeStorage(Sha256Hash hash) : IEvidenceStorage
    {
        public List<string> Deleted { get; } = [];
        public Task<StoredBlob> StoreAsync(string container, Stream content, CancellationToken ct) =>
            Task.FromResult(new StoredBlob(hash, 42));
        public Task<bool> ExistsAsync(string container, string blobName, CancellationToken ct) => Task.FromResult(true);
        public Task DeleteAsync(string container, string blobName, CancellationToken ct)
        {
            Deleted.Add(blobName);
            return Task.CompletedTask;
        }
    }

    private static CaseFile NewCase() =>
        CaseFile.Create(CaseFileReference.Create(2027, 1), "Case", "ana", DateTimeOffset.UnixEpoch);

    private static UploadEvidenceCommand Command(CaseFile c, string? clientHash = null) =>
        new(c.Id, "a.pdf", "application/pdf", Stream.Null, "ana", clientHash);

    [Fact]
    public async Task Registers_item_using_the_server_computed_hash_and_size()
    {
        var c = NewCase();
        var repo = new FakeRepository(c);
        var useCase = new UploadEvidenceUseCase(repo, new FakeStorage(Hash), TimeProvider.System);

        var item = await useCase.ExecuteAsync(Command(c), TestContext.Current.CancellationToken);

        Assert.Equal(Hash, item.Sha256);
        Assert.Equal(42, item.SizeBytes);
        Assert.Equal(1, repo.Saves);
    }

    [Fact]
    public async Task Accepts_a_matching_client_hash_case_insensitively()
    {
        var c = NewCase();
        var useCase = new UploadEvidenceUseCase(new FakeRepository(c), new FakeStorage(Hash), TimeProvider.System);

        await useCase.ExecuteAsync(Command(c, Hash.Value.ToUpperInvariant()), TestContext.Current.CancellationToken);

        Assert.Single(c.Items);
    }

    [Fact]
    public async Task Mismatching_client_hash_is_rejected_and_the_new_blob_removed()
    {
        var c = NewCase();
        var storage = new FakeStorage(Hash);
        var repo = new FakeRepository(c);
        var useCase = new UploadEvidenceUseCase(repo, storage, TimeProvider.System);

        await Assert.ThrowsAsync<HashMismatchException>(() =>
            useCase.ExecuteAsync(Command(c, new string('0', 64)), TestContext.Current.CancellationToken));

        Assert.Equal([Hash.Value], storage.Deleted);
        Assert.Equal(0, repo.Saves);
        Assert.Empty(c.Items);
    }

    [Fact]
    public async Task Duplicate_is_rejected_without_deleting_the_blob_of_the_existing_item()
    {
        var c = NewCase();
        c.AddEvidence("first.pdf", "application/pdf", 42, Hash, "ana", DateTimeOffset.UnixEpoch);
        var storage = new FakeStorage(Hash);
        var useCase = new UploadEvidenceUseCase(new FakeRepository(c), storage, TimeProvider.System);

        await Assert.ThrowsAsync<DuplicateEvidenceException>(() =>
            useCase.ExecuteAsync(Command(c), TestContext.Current.CancellationToken));

        Assert.Empty(storage.Deleted);
    }

    [Fact]
    public async Task Sealed_case_file_fails_fast_before_touching_storage()
    {
        var c = NewCase();
        c.Seal();
        var storage = new FakeStorage(Hash);
        var useCase = new UploadEvidenceUseCase(new FakeRepository(c), storage, TimeProvider.System);

        await Assert.ThrowsAsync<CaseFileSealedException>(() =>
            useCase.ExecuteAsync(Command(c), TestContext.Current.CancellationToken));

        Assert.Empty(storage.Deleted);
    }

    [Fact]
    public async Task Unknown_case_file_is_reported() =>
        await Assert.ThrowsAsync<CaseFileNotFoundException>(() =>
            new UploadEvidenceUseCase(new FakeRepository(null), new FakeStorage(Hash), TimeProvider.System)
                .ExecuteAsync(new UploadEvidenceCommand(Guid.NewGuid(), "a", "b", Stream.Null, "ana", null),
                    TestContext.Current.CancellationToken));
}
