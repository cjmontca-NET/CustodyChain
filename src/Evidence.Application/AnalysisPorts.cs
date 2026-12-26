using Analysis.Contracts;
using Evidence.Domain;

namespace Evidence.Application;

/// <summary>The AI side, behind a port: the Evidence API only knows "text in, proposals out".</summary>
public interface IEvidenceAnalyzer
{
    /// <exception cref="AnalysisUnavailableException">The analysis service could not be reached or failed.</exception>
    Task<EvidenceAnalysis> AnalyzeAsync(AnalysisRequest request, CancellationToken ct);
}

/// <summary>Turns an evidence file into the plain text that is analysed and redacted.</summary>
public interface ITextExtractor
{
    bool CanExtract(string contentType, string fileName);

    /// <summary>
    /// Deterministic: the same bytes always give the same text, because redaction offsets refer to it and are
    /// re-checked against it when a proposal is approved.
    /// </summary>
    /// <exception cref="UnsupportedEvidenceTypeException">The file is of an unsupported type or cannot be read.</exception>
    Task<string> ExtractAsync(Stream content, string contentType, string fileName, CancellationToken ct);
}

/// <summary>The bytes of a redacted copy, ready to be stored as a new evidence item.</summary>
public sealed record RedactedDocument(byte[] Content, string ContentType, string FileName);

public interface IEvidenceRedactor
{
    /// <summary>
    /// Builds a copy of the document in which every span is blacked out. The result must not contain the redacted
    /// text in any recoverable form (no overlay over text that is still there).
    /// </summary>
    Task<RedactedDocument> RedactAsync(
        string text, string originalFileName, string contentType, IReadOnlyList<RedactionSpan> spans, CancellationToken ct);
}

/// <summary>A pending proposal together with where it lives, so an inbox can show it without more queries.</summary>
public sealed record InboxProposal(AnalysisProposal Proposal, string FileName, string CaseReference, string CaseTitle);

public interface IProposalRepository
{
    void Add(AnalysisProposal proposal);

    Task<AnalysisProposal?> GetAsync(Guid id, CancellationToken ct);

    Task<IReadOnlyList<AnalysisProposal>> ListForEvidenceAsync(Guid evidenceItemId, CancellationToken ct);

    Task<IReadOnlyList<AnalysisProposal>> ListPendingAsync(Guid evidenceItemId, CancellationToken ct);

    /// <summary>Every pending proposal (oldest first) with the item and case file it belongs to: the approver's inbox.</summary>
    Task<IReadOnlyList<InboxProposal>> ListInboxAsync(int limit, CancellationToken ct);
}

/// <summary>Payload of a <see cref="ProposalKind.Classification"/> proposal.</summary>
public sealed record ClassificationPayload(string Category, string? Summary);

/// <summary>One span to black out. <see cref="Type"/> is a <see cref="PiiType"/> name; offsets are UTF-16 units of the extracted text.</summary>
public sealed record RedactionSpan(string Type, int Start, int Length, double Confidence, string Source);

/// <summary>
/// Payload of a <see cref="ProposalKind.Redaction"/> proposal. <see cref="TextSha256"/> pins the extracted text the
/// offsets refer to; the proposal cannot be approved if the extraction no longer produces exactly that text.
/// </summary>
public sealed record RedactionPayload(string TextSha256, IReadOnlyList<RedactionSpan> Spans);

public sealed class AnalysisUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class UnsupportedEvidenceTypeException(string message) : Exception(message);

public sealed class ProposalNotFoundException(Guid id) : Exception($"Proposal {id} was not found for this evidence item.");

/// <summary>The extracted text changed since the proposal was made, so its offsets cannot be trusted.</summary>
public sealed class ProposalOutdatedException(Guid id)
    : Exception($"Proposal {id} no longer matches the evidence text. Run a new analysis.");
