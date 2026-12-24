namespace Evidence.Domain;

/// <summary>
/// A file stored in a case file. Content is immutable: a redacted version is a new
/// derived item that points back to the original through <see cref="DerivedFromId"/>.
/// </summary>
public sealed class EvidenceItem
{
    private readonly List<string> _tags = [];

    private EvidenceItem() { } // EF Core

    internal EvidenceItem(
        Guid id,
        Guid caseFileId,
        string originalFileName,
        string contentType,
        long sizeBytes,
        Sha256Hash sha256,
        string blobName,
        string uploadedBy,
        DateTimeOffset uploadedAt,
        Guid? derivedFromId)
    {
        CurrentCustodian = uploadedBy;
        Id = id;
        CaseFileId = caseFileId;
        OriginalFileName = originalFileName;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        Sha256 = sha256;
        BlobName = blobName;
        UploadedBy = uploadedBy;
        UploadedAt = uploadedAt;
        DerivedFromId = derivedFromId;
    }

    public Guid Id { get; private set; }
    public Guid CaseFileId { get; private set; }
    public string OriginalFileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public Sha256Hash Sha256 { get; private set; }

    /// <summary>Blob name inside the case file container (equal to the SHA-256).</summary>
    public string BlobName { get; private set; } = string.Empty;

    public string UploadedBy { get; private set; } = string.Empty;

    /// <summary>Who is responsible for the item right now (starts as the uploader).</summary>
    public string CurrentCustodian { get; private set; } = string.Empty;
    public DateTimeOffset UploadedAt { get; private set; }

    /// <summary>Accepted classification (set only after human approval, phase 6).</summary>
    public string? Classification { get; private set; }

    public IReadOnlyList<string> Tags => _tags;
    public RedactionStatus RedactionStatus { get; private set; } = RedactionStatus.None;

    /// <summary>Original item this one was derived from (redaction), if any.</summary>
    public Guid? DerivedFromId { get; private set; }

    /// <summary>Hands the item to another custodian and returns the previous one.</summary>
    public string TransferTo(string newCustodian)
    {
        if (string.IsNullOrWhiteSpace(newCustodian))
        {
            throw new InvalidCustodyTransferException("The new custodian is required.");
        }

        newCustodian = newCustodian.Trim();
        if (string.Equals(newCustodian, CurrentCustodian, StringComparison.Ordinal))
        {
            throw new InvalidCustodyTransferException($"{newCustodian} is already the custodian of this item.");
        }

        var previous = CurrentCustodian;
        CurrentCustodian = newCustodian;
        return previous;
    }
}
