using Evidence.Domain;

namespace Evidence.Api.Endpoints;

public sealed record CreateCaseFileRequest(string Title);

public sealed record TransferRequest(string NewCustodian);

public sealed record CustodyEventResponse(
    long Sequence,
    Guid Id,
    Guid CaseFileId,
    Guid? EvidenceItemId,
    string Actor,
    string Action,
    DateTimeOffset OccurredAt,
    IReadOnlyDictionary<string, string> Details,
    string PreviousHash,
    string Hash)
{
    public static CustodyEventResponse From(CustodyEvent e) => new(
        e.Sequence, e.Id, e.CaseFileId, e.EvidenceItemId, e.Actor, e.Action.ToString(),
        e.OccurredAt, e.GetDetails(), e.PreviousHash.Value, e.Hash.Value);
}

public sealed record EvidenceItemResponse(
    Guid Id,
    Guid CaseFileId,
    string OriginalFileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    string UploadedBy,
    string CurrentCustodian,
    DateTimeOffset UploadedAt,
    string? Classification,
    IReadOnlyList<string> Tags,
    string RedactionStatus,
    Guid? DerivedFromId)
{
    public static EvidenceItemResponse From(EvidenceItem i) => new(
        i.Id, i.CaseFileId, i.OriginalFileName, i.ContentType, i.SizeBytes, i.Sha256.Value,
        i.UploadedBy, i.CurrentCustodian, i.UploadedAt, i.Classification, i.Tags, i.RedactionStatus.ToString(), i.DerivedFromId);
}

public sealed record CaseFileSummaryResponse(
    Guid Id, string Reference, string Title, string Status, string CreatedBy, DateTimeOffset CreatedAt, int ItemCount)
{
    public static CaseFileSummaryResponse From(Evidence.Application.CaseFileSummary c) =>
        new(c.Id, c.Reference, c.Title, c.Status.ToString(), c.CreatedBy, c.CreatedAt, c.ItemCount);
}

public sealed record CaseFileResponse(
    Guid Id,
    string Reference,
    string Title,
    string Status,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    IReadOnlyList<EvidenceItemResponse> Items)
{
    public static CaseFileResponse From(CaseFile c) => new(
        c.Id, c.Reference.Value, c.Title, c.Status.ToString(), c.CreatedBy, c.CreatedAt,
        [.. c.Items.OrderBy(i => i.UploadedAt).Select(EvidenceItemResponse.From)]);
}
