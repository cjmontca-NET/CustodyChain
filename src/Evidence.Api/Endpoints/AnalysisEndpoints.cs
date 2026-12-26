using System.Security.Claims;
using System.Text.Json;
using Evidence.Api.Security;
using Evidence.Application;
using Evidence.Domain;

namespace Evidence.Api.Endpoints;

/// <summary>
/// AI-assisted analysis. The model only <em>proposes</em> (business rule 6): analysing creates pending proposals, and a
/// Custodian's approval is what applies them, as a custody event that names the approver.
/// </summary>
public static class AnalysisEndpoints
{
    public static IEndpointRouteBuilder MapAnalysisEndpoints(this IEndpointRouteBuilder app)
    {
        // The approver's inbox: every proposal still waiting for a decision, across all case files.
        app.MapGet("/api/proposals/pending", async (int? limit, AnalysisUseCases useCases, CancellationToken ct) =>
                Results.Ok((await useCases.ListInboxAsync(limit ?? 100, ct)).Select(InboxProposalResponse.From)))
            .WithTags("AI analysis")
            .RequireAuthorization(Policies.ReadMetadata)
            .WithName("ListPendingProposals")
            .Produces<IEnumerable<InboxProposalResponse>>();

        var group = app.MapGroup("/api/evidence/{id:guid}").WithTags("AI analysis");

        group.MapPost("/analysis", async (Guid id, ClaimsPrincipal user, AnalysisUseCases useCases, CancellationToken ct) =>
            {
                var outcome = await useCases.AnalyzeAsync(id, user.GetActor(), ct);
                return Results.Ok(AnalysisResponse.From(outcome));
            })
            .RequireAuthorization(Policies.Analyze)
            .WithName("AnalyzeEvidence")
            .Produces<AnalysisResponse>()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapGet("/proposals", async (Guid id, AnalysisUseCases useCases, CancellationToken ct) =>
                Results.Ok((await useCases.ListProposalsAsync(id, ct)).Select(ProposalResponse.From)))
            .RequireAuthorization(Policies.ReadMetadata)
            .WithName("ListProposals")
            .Produces<IEnumerable<ProposalResponse>>();

        group.MapPost("/proposals/{proposalId:guid}/approve", async (
                Guid id, Guid proposalId, ClaimsPrincipal user, AnalysisUseCases useCases, CancellationToken ct) =>
            Results.Ok(ApprovalResponse.From(await useCases.ApproveAsync(id, proposalId, user.GetActor(), ct))))
            .RequireAuthorization(Policies.Approve)
            .WithName("ApproveProposal")
            .Produces<ApprovalResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}

public sealed record InboxProposalResponse(ProposalResponse Proposal, string FileName, string CaseReference, string CaseTitle, Guid CaseFileId)
{
    public static InboxProposalResponse From(InboxProposal i) =>
        new(ProposalResponse.From(i.Proposal), i.FileName, i.CaseReference, i.CaseTitle, i.Proposal.CaseFileId);
}

public sealed record ProposalResponse(
    Guid Id,
    Guid EvidenceItemId,
    string Kind,
    string Status,
    double Confidence,
    string ProposedBy,
    DateTimeOffset ProposedAt,
    string? DecidedBy,
    DateTimeOffset? DecidedAt,
    Guid? ResultEvidenceItemId,
    JsonElement Details)
{
    public static ProposalResponse From(AnalysisProposal p)
    {
        using var details = JsonDocument.Parse(p.PayloadJson);
        return new ProposalResponse(
            p.Id, p.EvidenceItemId, p.Kind.ToString(), p.Status.ToString(), p.Confidence, p.ProposedBy, p.ProposedAt,
            p.DecidedBy, p.DecidedAt, p.ResultEvidenceItemId, details.RootElement.Clone());
    }
}

/// <summary>What the AI found. The findings themselves live in the redaction proposal, as offsets and never as text.</summary>
public sealed record AnalysisResponse(
    bool ModelUsed,
    string? Category,
    string? Summary,
    double Confidence,
    int PiiFindings,
    IReadOnlyList<ProposalResponse> Proposals)
{
    public static AnalysisResponse From(AnalysisOutcome o) => new(
        o.Analysis.ModelUsed, o.Analysis.Category, o.Analysis.Summary, o.Analysis.Confidence,
        o.Analysis.PiiFindings.Count, o.Proposals.Select(ProposalResponse.From).ToList());
}

public sealed record ApprovalResponse(ProposalResponse Proposal, EvidenceItemResponse Item, EvidenceItemResponse? DerivedItem)
{
    public static ApprovalResponse From(ApprovalOutcome o) => new(
        ProposalResponse.From(o.Proposal),
        EvidenceItemResponse.From(o.Item),
        o.DerivedItem is null ? null : EvidenceItemResponse.From(o.DerivedItem));
}
