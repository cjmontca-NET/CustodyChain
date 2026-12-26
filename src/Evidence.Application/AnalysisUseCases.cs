using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Analysis.Contracts;
using Evidence.Domain;

namespace Evidence.Application;

/// <summary>The analysis as returned by the AI plus the proposals that were stored from it.</summary>
public sealed record AnalysisOutcome(EvidenceAnalysis Analysis, IReadOnlyList<AnalysisProposal> Proposals);

/// <summary>The effect of an approval: the decided proposal, the item, and the redacted copy if one was created.</summary>
public sealed record ApprovalOutcome(AnalysisProposal Proposal, EvidenceItem Item, EvidenceItem? DerivedItem);

/// <summary>
/// Business rule 6: AI output is a proposal until a human approves it. <see cref="AnalyzeAsync"/> only ever creates
/// inert proposals; <see cref="ApproveAsync"/> is the single place where they take effect, and each effect is a
/// custody event naming the person who approved.
/// </summary>
public sealed class AnalysisUseCases(
    ICaseFileRepository repository,
    IProposalRepository proposals,
    ICustodyLog custodyLog,
    EvidenceUseCases evidence,
    ITextExtractor extractor,
    IEvidenceAnalyzer analyzer,
    IEvidenceRedactor redactor,
    IEvidenceStorage storage,
    TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<IReadOnlyList<InboxProposal>> ListInboxAsync(int limit, CancellationToken ct) =>
        proposals.ListInboxAsync(Math.Clamp(limit, 1, 200), ct);

    public async Task<IReadOnlyList<AnalysisProposal>> ListProposalsAsync(Guid evidenceId, CancellationToken ct)
    {
        var item = await evidence.GetAsync(evidenceId, ct);
        return await proposals.ListForEvidenceAsync(item.Id, ct);
    }

    /// <summary>
    /// Reads the item (a <c>Viewed</c> event with the reason "analysis": sending the content to the analysis service
    /// is a read like any other, rule 5), asks the AI, and stores what it suggests as pending proposals. Any earlier
    /// pending proposal of the item is superseded.
    /// </summary>
    public async Task<AnalysisOutcome> AnalyzeAsync(Guid evidenceId, string actor, CancellationToken ct)
    {
        var item = await evidence.GetAsync(evidenceId, ct);
        if (!extractor.CanExtract(item.ContentType, item.OriginalFileName))
        {
            throw new UnsupportedEvidenceTypeException(
                $"Content type '{item.ContentType}' cannot be analysed. Supported: plain text and PDF documents.");
        }

        string text;
        var content = await evidence.OpenContentAsync(
            evidenceId, actor, CustodyAction.Viewed, recordAccess: true, ct, reason: "analysis");
        await using (content.Stream)
        {
            text = await extractor.ExtractAsync(content.Stream, item.ContentType, item.OriginalFileName, ct);
        }

        var analysis = await analyzer.AnalyzeAsync(new AnalysisRequest(item.OriginalFileName, item.ContentType, text), ct);

        var now = clock.GetUtcNow();
        foreach (var previous in await proposals.ListPendingAsync(item.Id, ct))
        {
            previous.Supersede(now);
        }

        item.ClearRedactionProposal();
        var created = new List<AnalysisProposal>();

        if (analysis.ModelUsed && analysis.Category is not null)
        {
            created.Add(AnalysisProposal.Create(
                item.Id, item.CaseFileId, ProposalKind.Classification,
                JsonSerializer.Serialize(new ClassificationPayload(analysis.Category, analysis.Summary), Json),
                analysis.Confidence, actor, now));
        }

        if (analysis.PiiFindings.Count > 0)
        {
            var payload = new RedactionPayload(
                TextHash(text),
                analysis.PiiFindings.Select(f => new RedactionSpan(f.Type.ToString(), f.Start, f.Length, f.Confidence, f.Source.ToString())).ToList());
            var proposal = AnalysisProposal.Create(
                item.Id, item.CaseFileId, ProposalKind.Redaction, JsonSerializer.Serialize(payload, Json),
                analysis.PiiFindings.Average(f => f.Confidence), actor, now);
            created.Add(proposal);

            // The log never carries the personal data itself: only how many findings of which kind.
            custodyLog.Record(CustodyEvent.Draft(
                item.CaseFileId, item.Id, actor, CustodyAction.RedactionProposed, now,
                new Dictionary<string, string>
                {
                    ["findings"] = analysis.PiiFindings.Count.ToString(CultureInfo.InvariantCulture),
                    ["proposalId"] = proposal.Id.ToString(),
                    ["types"] = string.Join(',', analysis.PiiFindings.GroupBy(f => f.Type).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}")),
                }));
            item.MarkRedactionProposed();
        }

        foreach (var proposal in created)
        {
            proposals.Add(proposal);
        }

        await repository.SaveChangesAsync(ct);
        return new AnalysisOutcome(analysis, created);
    }

    /// <summary>Applies a pending proposal on behalf of a person and records who did it.</summary>
    public async Task<ApprovalOutcome> ApproveAsync(Guid evidenceId, Guid proposalId, string approver, CancellationToken ct)
    {
        var item = await evidence.GetAsync(evidenceId, ct);
        var proposal = await proposals.GetAsync(proposalId, ct);
        if (proposal is null || proposal.EvidenceItemId != item.Id)
        {
            throw new ProposalNotFoundException(proposalId);
        }

        return proposal.Kind switch
        {
            ProposalKind.Classification => await ApproveClassificationAsync(item, proposal, approver, ct),
            ProposalKind.Redaction => await ApproveRedactionAsync(item, proposal, approver, ct),
            _ => throw new InvalidOperationException($"Unknown proposal kind {proposal.Kind}."),
        };
    }

    private async Task<ApprovalOutcome> ApproveClassificationAsync(
        EvidenceItem item, AnalysisProposal proposal, string approver, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var payload = JsonSerializer.Deserialize<ClassificationPayload>(proposal.PayloadJson, Json)!;

        proposal.Approve(approver, now); // throws unless still pending
        var previous = item.Classify(payload.Category);

        var details = new Dictionary<string, string>
        {
            ["category"] = payload.Category,
            ["proposalId"] = proposal.Id.ToString(),
            ["proposedBy"] = proposal.ProposedBy,
        };
        if (previous is not null)
        {
            details["previous"] = previous;
        }

        custodyLog.Record(CustodyEvent.Draft(item.CaseFileId, item.Id, approver, CustodyAction.Classified, now, details));
        await repository.SaveChangesAsync(ct);
        return new ApprovalOutcome(proposal, item, null);
    }

    private async Task<ApprovalOutcome> ApproveRedactionAsync(
        EvidenceItem item, AnalysisProposal proposal, string approver, CancellationToken ct)
    {
        var caseFile = await repository.GetAsync(item.CaseFileId, ct) ?? throw new CaseFileNotFoundException(item.CaseFileId);
        if (caseFile.Status != CaseFileStatus.Open)
        {
            throw new CaseFileSealedException(caseFile.Reference.Value); // rule 3: no redactions once sealed
        }

        if (proposal.Status != ProposalStatus.Pending)
        {
            throw new ProposalNotPendingException(proposal.Id, proposal.Status);
        }

        var payload = JsonSerializer.Deserialize<RedactionPayload>(proposal.PayloadJson, Json)!;
        var container = ContainerNaming.For(item.CaseFileId);

        string text;
        await using (var source = await storage.OpenReadAsync(container, item.BlobName, ct))
        {
            text = await extractor.ExtractAsync(source, item.ContentType, item.OriginalFileName, ct);
        }

        if (!string.Equals(TextHash(text), payload.TextSha256, StringComparison.Ordinal))
        {
            throw new ProposalOutdatedException(proposal.Id);
        }

        var redacted = await redactor.RedactAsync(text, item.OriginalFileName, item.ContentType, payload.Spans, ct);
        StoredBlob stored;
        using (var buffer = new MemoryStream(redacted.Content, writable: false))
        {
            stored = await storage.StoreAsync(container, buffer, ct);
        }

        try
        {
            var now = clock.GetUtcNow();
            var derived = caseFile.AddDerivedEvidence(
                item, redacted.FileName, redacted.ContentType, stored.SizeBytes, stored.Sha256, approver, now);
            proposal.Approve(approver, now, derived.Id);
            item.MarkRedacted();

            custodyLog.Record(CustodyEvent.Draft(
                item.CaseFileId, item.Id, approver, CustodyAction.RedactionApproved, now,
                new Dictionary<string, string>
                {
                    ["derivedItemId"] = derived.Id.ToString(),
                    ["derivedSha256"] = derived.Sha256.Value,
                    ["findings"] = payload.Spans.Count.ToString(CultureInfo.InvariantCulture),
                    ["proposalId"] = proposal.Id.ToString(),
                    ["proposedBy"] = proposal.ProposedBy,
                }));
            // The copy is a new item with its own history, which starts here.
            custodyLog.Record(CustodyEvent.Draft(
                item.CaseFileId, derived.Id, approver, CustodyAction.Registered, now,
                new Dictionary<string, string>
                {
                    ["contentType"] = derived.ContentType,
                    ["derivedFrom"] = item.Id.ToString(),
                    ["fileName"] = derived.OriginalFileName,
                    ["sha256"] = derived.Sha256.Value,
                    ["sizeBytes"] = derived.SizeBytes.ToString(CultureInfo.InvariantCulture),
                }));

            await repository.SaveChangesAsync(caseFile, ct);
            return new ApprovalOutcome(proposal, item, derived);
        }
        catch (DuplicateEvidenceException)
        {
            throw; // an identical copy already exists, and its blob is the one we just "stored"
        }
        catch
        {
            if (!caseFile.ContainsHash(stored.Sha256))
            {
                await storage.DeleteAsync(container, stored.Sha256.Value, CancellationToken.None);
            }

            throw;
        }
    }

    private static string TextHash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
