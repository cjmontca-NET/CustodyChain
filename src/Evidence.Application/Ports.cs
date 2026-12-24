using Evidence.Domain;

namespace Evidence.Application;

/// <summary>Result of persisting a stream: what the server itself measured while reading it.</summary>
public sealed record StoredBlob(Sha256Hash Sha256, long SizeBytes);

/// <summary>Binary storage port. Containers are per case file; blob name = SHA-256.</summary>
public interface IEvidenceStorage
{
    /// <summary>
    /// Streams <paramref name="content"/> into storage, computing the SHA-256 on the fly,
    /// and leaves it addressable as <c>{container}/{sha256}</c>.
    /// </summary>
    Task<StoredBlob> StoreAsync(string container, Stream content, CancellationToken ct);

    Task<bool> ExistsAsync(string container, string blobName, CancellationToken ct);

    Task DeleteAsync(string container, string blobName, CancellationToken ct);
}

public interface ICaseFileRepository
{
    /// <summary>Next free reference for the given year (backed by a database sequence).</summary>
    Task<CaseFileReference> NextReferenceAsync(int year, CancellationToken ct);

    void Add(CaseFile caseFile);

    Task<CaseFile?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>Persists changes. Throws <see cref="DuplicateEvidenceException"/> on a unique-hash race.</summary>
    Task SaveChangesAsync(CaseFile caseFile, CancellationToken ct);
}

public sealed class CaseFileNotFoundException(Guid id)
    : Exception($"Case file {id} was not found.");

/// <summary>The client-supplied hash does not match what the server computed.</summary>
public sealed class HashMismatchException(string expected, string actual)
    : Exception($"Client-supplied SHA-256 {expected} does not match the server-computed {actual}.");
