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

    /// <summary>Opens a seekable read stream (needed for HTTP Range requests).</summary>
    Task<Stream> OpenReadAsync(string container, string blobName, CancellationToken ct);

    Task DeleteAsync(string container, string blobName, CancellationToken ct);
}

/// <summary>A case file as a list row: no items, just how many there are.</summary>
public sealed record CaseFileSummary(
    Guid Id, string Reference, string Title, CaseFileStatus Status, string CreatedBy, DateTimeOffset CreatedAt, int ItemCount);

public interface ICaseFileRepository
{
    /// <summary>Next free reference for the given year (backed by a database sequence).</summary>
    Task<CaseFileReference> NextReferenceAsync(int year, CancellationToken ct);

    void Add(CaseFile caseFile);

    Task<CaseFile?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>The most recent case files (newest first) without their items, for list screens.</summary>
    Task<IReadOnlyList<CaseFileSummary>> ListAsync(int limit, CancellationToken ct);

    Task<EvidenceItem?> GetEvidenceItemAsync(Guid id, CancellationToken ct);

    /// <summary>Items (in any case file) whose content has this SHA-256, oldest first.</summary>
    Task<IReadOnlyList<EvidenceItem>> FindEvidenceByHashAsync(Sha256Hash hash, int limit, CancellationToken ct);

    /// <summary>
    /// Persists changes, including any custody events recorded through <see cref="ICustodyLog"/>, in one
    /// transaction. Throws <see cref="DuplicateEvidenceException"/> on a unique-hash race.
    /// </summary>
    Task SaveChangesAsync(CaseFile caseFile, CancellationToken ct);

    /// <summary>Same, for operations that only touch an evidence item.
    /// Throws <see cref="ConcurrencyConflictException"/> if someone else changed it meanwhile.</summary>
    Task SaveChangesAsync(CancellationToken ct);
}

/// <summary>
/// Append-only, hash-chained custody log. <see cref="Record"/> only stages the event: it is chained
/// (sequence, previous hash, hash) and written atomically with the business change when the repository saves.
/// </summary>
public interface ICustodyLog
{
    void Record(CustodyEvent draft);

    /// <summary>Events of one item plus the case-level events (e.g. <c>Sealed</c>) of its case file, in order.</summary>
    Task<IReadOnlyList<CustodyEvent>> ListForEvidenceAsync(Guid evidenceItemId, Guid caseFileId, CancellationToken ct);

    /// <summary>Re-computes the whole chain from the first event.</summary>
    Task<ChainVerification> VerifyChainAsync(CancellationToken ct);

    /// <summary>
    /// Re-computes the chain from <paramref name="fromSequence"/> to the latest event. The starting event's own
    /// <c>PreviousHash</c> is taken as given: integrity is proven <em>from</em> that event onwards.
    /// </summary>
    Task<ChainVerification> VerifyChainFromAsync(long fromSequence, CancellationToken ct);

    /// <summary>Events <paramref name="fromSequence"/>..<paramref name="toSequence"/> (inclusive) in order. Missing rows are simply absent.</summary>
    Task<IReadOnlyList<CustodyEvent>> ListRangeAsync(long fromSequence, long toSequence, CancellationToken ct);
}

public sealed class EvidenceItemNotFoundException(Guid id)
    : Exception($"Evidence item {id} was not found.");

/// <summary>The row was modified by someone else between read and write (optimistic concurrency).</summary>
public sealed class ConcurrencyConflictException()
    : Exception("The resource was modified by another request. Reload it and try again.");

public sealed class CaseFileNotFoundException(Guid id)
    : Exception($"Case file {id} was not found.");

/// <summary>The client-supplied hash does not match what the server computed.</summary>
public sealed class HashMismatchException(string expected, string actual)
    : Exception($"Client-supplied SHA-256 {expected} does not match the server-computed {actual}.");
