namespace Evidence.Domain;

public enum ProposalKind
{
    /// <summary>The AI suggests a category for the item.</summary>
    Classification = 0,

    /// <summary>The AI suggests personal data to black out in a derived copy.</summary>
    Redaction = 1,
}

public enum ProposalStatus
{
    /// <summary>Waiting for a human decision. Has no effect on the evidence.</summary>
    Pending = 0,

    /// <summary>A human approved it; the effect was applied and logged in the custody log.</summary>
    Approved = 1,

    /// <summary>A newer analysis of the same item replaced it before anyone decided.</summary>
    Superseded = 2,
}

/// <summary>
/// Something the AI suggests about an evidence item. Business rule 6: a proposal is inert. It only becomes effective
/// when a person approves it, and that approval is a custody event naming the approver.
/// </summary>
public sealed class AnalysisProposal
{
    private AnalysisProposal() { } // EF Core

    private AnalysisProposal(
        Guid id, Guid evidenceItemId, Guid caseFileId, ProposalKind kind, string payloadJson,
        double confidence, string proposedBy, DateTimeOffset proposedAt)
    {
        Id = id;
        EvidenceItemId = evidenceItemId;
        CaseFileId = caseFileId;
        Kind = kind;
        PayloadJson = payloadJson;
        Confidence = confidence;
        ProposedBy = proposedBy;
        ProposedAt = proposedAt;
        Status = ProposalStatus.Pending;
    }

    public Guid Id { get; private set; }
    public Guid EvidenceItemId { get; private set; }
    public Guid CaseFileId { get; private set; }
    public ProposalKind Kind { get; private set; }
    public ProposalStatus Status { get; private set; }

    /// <summary>What is being proposed, as JSON; its shape depends on <see cref="Kind"/> (see the application layer).</summary>
    public string PayloadJson { get; private set; } = string.Empty;

    public double Confidence { get; private set; }

    /// <summary>The person who asked for the analysis (the AI itself has no identity).</summary>
    public string ProposedBy { get; private set; } = string.Empty;
    public DateTimeOffset ProposedAt { get; private set; }

    public string? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }

    /// <summary>For an approved redaction: the derived item that was created.</summary>
    public Guid? ResultEvidenceItemId { get; private set; }

    public static AnalysisProposal Create(
        Guid evidenceItemId, Guid caseFileId, ProposalKind kind, string payloadJson,
        double confidence, string proposedBy, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(proposedBy);

        return new AnalysisProposal(
            Guid.NewGuid(), evidenceItemId, caseFileId, kind, payloadJson,
            double.IsNaN(confidence) ? 0 : Math.Clamp(confidence, 0, 1), proposedBy, now);
    }

    public void Approve(string approver, DateTimeOffset now, Guid? resultEvidenceItemId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(approver);
        EnsurePending();

        Status = ProposalStatus.Approved;
        DecidedBy = approver;
        DecidedAt = now;
        ResultEvidenceItemId = resultEvidenceItemId;
    }

    public void Supersede(DateTimeOffset now)
    {
        EnsurePending();
        Status = ProposalStatus.Superseded;
        DecidedAt = now;
    }

    private void EnsurePending()
    {
        if (Status != ProposalStatus.Pending)
        {
            throw new ProposalNotPendingException(Id, Status);
        }
    }
}

/// <summary>A proposal can be decided once, while it is pending.</summary>
public sealed class ProposalNotPendingException(Guid id, ProposalStatus status)
    : DomainException($"Proposal {id} is {status} and can no longer be approved.");
