namespace Evidence.Domain;

/// <summary>Aggregate root: a container of evidence for an administrative or legal case.</summary>
public sealed class CaseFile
{
    private readonly List<EvidenceItem> _items = [];

    private CaseFile() { } // EF Core

    private CaseFile(Guid id, CaseFileReference reference, string title, string createdBy, DateTimeOffset createdAt)
    {
        Id = id;
        Reference = reference;
        Title = title;
        CreatedBy = createdBy;
        CreatedAt = createdAt;
        Status = CaseFileStatus.Open;
    }

    public Guid Id { get; private set; }
    public CaseFileReference Reference { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public CaseFileStatus Status { get; private set; }
    public string CreatedBy { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public IReadOnlyCollection<EvidenceItem> Items => _items;

    public static CaseFile Create(CaseFileReference reference, string title, string createdBy, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(createdBy);

        return new CaseFile(Guid.NewGuid(), reference, title.Trim(), createdBy, now);
    }

    /// <summary>Registers a new evidence item. Enforces business rules 2 and 3.</summary>
    public EvidenceItem AddEvidence(
        string originalFileName,
        string contentType,
        long sizeBytes,
        Sha256Hash sha256,
        string uploadedBy,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(originalFileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(uploadedBy);
        ArgumentOutOfRangeException.ThrowIfNegative(sizeBytes);

        if (Status != CaseFileStatus.Open)
        {
            throw new CaseFileSealedException(Reference.Value);
        }

        if (ContainsHash(sha256))
        {
            throw new DuplicateEvidenceException(Reference.Value, sha256);
        }

        var item = new EvidenceItem(
            Guid.NewGuid(), Id, originalFileName, contentType, sizeBytes, sha256,
            blobName: sha256.Value, uploadedBy, now, derivedFromId: null);
        _items.Add(item);
        return item;
    }

    /// <summary>
    /// Registers a redacted copy of <paramref name="original"/>: a new item with its own hash that points back to the
    /// original, which is never touched. Business rule 3 applies: a sealed case file accepts no redactions.
    /// </summary>
    public EvidenceItem AddDerivedEvidence(
        EvidenceItem original,
        string fileName,
        string contentType,
        long sizeBytes,
        Sha256Hash sha256,
        string createdBy,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(createdBy);

        if (original.CaseFileId != Id)
        {
            throw new ArgumentException("The original item belongs to another case file.", nameof(original));
        }

        if (Status != CaseFileStatus.Open)
        {
            throw new CaseFileSealedException(Reference.Value);
        }

        if (ContainsHash(sha256))
        {
            throw new DuplicateEvidenceException(Reference.Value, sha256);
        }

        var item = new EvidenceItem(
            Guid.NewGuid(), Id, fileName, contentType, sizeBytes, sha256,
            blobName: sha256.Value, createdBy, now, derivedFromId: original.Id);
        _items.Add(item);
        return item;
    }

    public bool ContainsHash(Sha256Hash sha256) => _items.Any(i => i.Sha256 == sha256);

    public void Seal()
    {
        if (Status != CaseFileStatus.Open)
        {
            throw new CaseFileSealedException(Reference.Value);
        }

        Status = CaseFileStatus.Sealed;
    }
}
