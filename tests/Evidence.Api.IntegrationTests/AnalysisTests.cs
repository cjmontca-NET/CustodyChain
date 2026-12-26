using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Analysis.Contracts;
using Evidence.Api.Endpoints;
using Npgsql;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Evidence.Api.IntegrationTests;

/// <summary>
/// Phase 6, end to end on real PostgreSQL, Azurite and Keycloak: the AI only proposes; a Custodian's approval is what
/// changes the evidence, and every effect is a custody event with the approver's name. The model itself is scripted
/// (<see cref="ScriptedAnalyzer"/>); the real agent has its own tests.
/// </summary>
public sealed class AnalysisTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _investigator = factory.As(TestUsers.Investigator);
    private readonly HttpClient _custodian = factory.As(TestUsers.Custodian);
    private readonly HttpClient _auditor = factory.As(TestUsers.Auditor);

    private const string Report =
        "Acta de inspección.\nTitular: Marta Vidal, DNI 12345678Z, correo marta@example.org.\nFin del acta.";

    private async Task<(CaseFileResponse CaseFile, EvidenceItemResponse Item)> SeedTextAsync(string text = Report)
    {
        factory.Analyzer.Reset();
        var caseFile = await _investigator.CreateCaseFileAsync();
        var item = await _investigator.UploadOkAsync(caseFile.Id, Encoding.UTF8.GetBytes(text), "acta.txt", "text/plain");
        return (caseFile, item);
    }

    private async Task<AnalysisResponse> AnalyzeOkAsync(Guid evidenceId, HttpClient? as_ = null)
    {
        var response = await (as_ ?? _investigator).PostAsync($"/api/evidence/{evidenceId}/analysis", null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AnalysisResponse>(Json, Ct))!;
    }

    private static ProposalResponse Of(AnalysisResponse analysis, string kind) =>
        Assert.Single(analysis.Proposals, p => p.Kind == kind);

    private Task<HttpResponseMessage> ApproveAsync(HttpClient client, Guid evidenceId, Guid proposalId) =>
        client.PostAsync($"/api/evidence/{evidenceId}/proposals/{proposalId}/approve", null, Ct);

    private async Task<ApprovalResponse> ApproveOkAsync(Guid evidenceId, Guid proposalId)
    {
        var response = await ApproveAsync(_custodian, evidenceId, proposalId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApprovalResponse>(Json, Ct))!;
    }

    private async Task<byte[]> DownloadAsync(Guid evidenceId)
    {
        var response = await _investigator.GetAsync($"/api/evidence/{evidenceId}/content", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync(Ct);
    }

    // ------------------------------------------------------------------ analysing only proposes

    [Fact]
    public async Task Analysing_creates_pending_proposals_and_changes_nothing()
    {
        var (_, item) = await SeedTextAsync();

        var analysis = await AnalyzeOkAsync(item.Id);

        Assert.True(analysis.ModelUsed);
        Assert.Equal("Report", analysis.Category);
        Assert.Equal(3, analysis.PiiFindings);
        Assert.All(analysis.Proposals, p => Assert.Equal("Pending", p.Status));
        Assert.Equal(["Classification", "Redaction"], analysis.Proposals.Select(p => p.Kind).Order());

        var fetched = (await _investigator.GetFromJsonAsync<EvidenceItemResponse>($"/api/evidence/{item.Id}", Ct))!;
        Assert.Null(fetched.Classification); // rule 6: nothing is effective yet
        Assert.Equal("Proposed", fetched.RedactionStatus);
        Assert.Equal(item.Sha256, fetched.Sha256);

        var caseFile = (await _investigator.GetFromJsonAsync<CaseFileResponse>($"/api/case-files/{item.CaseFileId}", Ct))!;
        Assert.Single(caseFile.Items); // no derived copy yet
    }

    [Fact]
    public async Task The_analysis_service_receives_the_extracted_text_and_the_file_name()
    {
        var text = $"{Report}\nRef {Guid.NewGuid()}"; // unique: the analyzer is shared by every test of the class
        var (_, item) = await SeedTextAsync(text);

        await AnalyzeOkAsync(item.Id);

        var request = Assert.Single(factory.Analyzer.Requests, r => r.Text == text);
        Assert.Equal("acta.txt", request.FileName);
        Assert.Equal("text/plain", request.ContentType);
    }

    [Fact]
    public async Task Analysing_is_a_content_read_and_leaves_a_Viewed_and_a_RedactionProposed_event_without_personal_data()
    {
        var (_, item) = await SeedTextAsync();
        var analysis = await AnalyzeOkAsync(item.Id);

        var events = await _investigator.GetCustodyAsync(item.Id);

        Assert.Equal(["Registered", "Viewed", "RedactionProposed"], events.Select(e => e.Action));
        var viewed = events[1];
        Assert.Equal("investigator", viewed.Actor);
        Assert.Equal("analysis", viewed.Details["reason"]);
        var proposed = events[2];
        Assert.Equal("investigator", proposed.Actor);
        Assert.Equal("3", proposed.Details["findings"]);
        Assert.Equal(Of(analysis, "Redaction").Id.ToString(), proposed.Details["proposalId"]);
        Assert.Equal("DniNie:1,Email:1,Name:1", proposed.Details["types"]);

        var log = JsonSerializer.Serialize(events, Json);
        Assert.DoesNotContain(ScriptedAnalyzer.SecretName, log);
        Assert.DoesNotContain(ScriptedAnalyzer.SecretId, log);
        Assert.DoesNotContain(ScriptedAnalyzer.SecretMail, log);
        Assert.True((await _investigator.VerifyChainAsync()).IsValid);
    }

    [Fact]
    public async Task Proposals_carry_offsets_never_the_personal_text()
    {
        var (_, item) = await SeedTextAsync();
        await AnalyzeOkAsync(item.Id);

        var body = await (await _auditor.GetAsync($"/api/evidence/{item.Id}/proposals", Ct)).Content.ReadAsStringAsync(Ct);

        Assert.DoesNotContain(ScriptedAnalyzer.SecretName, body);
        Assert.DoesNotContain(ScriptedAnalyzer.SecretId, body);
        var proposals = JsonSerializer.Deserialize<List<ProposalResponse>>(body, Json)!;
        var redaction = proposals.Single(p => p.Kind == "Redaction");
        var spans = redaction.Details.GetProperty("spans").EnumerateArray().ToList();
        Assert.Equal(3, spans.Count);
        var first = spans.First(s => s.GetProperty("type").GetString() == "Name");
        Assert.Equal(Report.IndexOf(ScriptedAnalyzer.SecretName, StringComparison.Ordinal), first.GetProperty("start").GetInt32());
        Assert.Equal(ScriptedAnalyzer.SecretName.Length, first.GetProperty("length").GetInt32());
        Assert.Equal(64, redaction.Details.GetProperty("textSha256").GetString()!.Length);
    }

    [Fact]
    public async Task Without_findings_there_is_no_redaction_proposal_and_no_event()
    {
        var (_, item) = await SeedTextAsync("Un documento sin datos personales.");

        var analysis = await AnalyzeOkAsync(item.Id);

        Assert.Equal(0, analysis.PiiFindings);
        Assert.Equal("Classification", Assert.Single(analysis.Proposals).Kind);
        Assert.Equal(
            ["Registered", "Viewed"],
            (await _investigator.GetCustodyAsync(item.Id)).Select(e => e.Action));
        Assert.Equal("None", (await _investigator.GetFromJsonAsync<EvidenceItemResponse>($"/api/evidence/{item.Id}", Ct))!.RedactionStatus);
    }

    [Fact]
    public async Task When_the_model_is_down_the_validators_findings_still_become_a_redaction_proposal()
    {
        var (_, item) = await SeedTextAsync();
        factory.Analyzer.Handler = r => new EvidenceAnalysis(
            null, null, 0, ModelUsed: false,
            [.. ScriptedAnalyzer.Find(r.Text, ScriptedAnalyzer.SecretId, PiiType.DniNie, PiiSource.Rule)]);

        var analysis = await AnalyzeOkAsync(item.Id);

        Assert.False(analysis.ModelUsed);
        Assert.Null(analysis.Category);
        Assert.Equal("Redaction", Assert.Single(analysis.Proposals).Kind); // no classification to propose
    }

    [Fact]
    public async Task A_new_analysis_supersedes_the_pending_proposals_of_the_item()
    {
        var (_, item) = await SeedTextAsync();
        var first = await AnalyzeOkAsync(item.Id);
        var second = await AnalyzeOkAsync(item.Id);

        var all = (await _investigator.GetFromJsonAsync<List<ProposalResponse>>($"/api/evidence/{item.Id}/proposals", Json, Ct))!;

        Assert.Equal(4, all.Count);
        Assert.All(first.Proposals, p => Assert.Equal("Superseded", all.Single(a => a.Id == p.Id).Status));
        Assert.All(second.Proposals, p => Assert.Equal("Pending", all.Single(a => a.Id == p.Id).Status));
        Assert.Equal(HttpStatusCode.Conflict, (await ApproveAsync(_custodian, item.Id, Of(first, "Classification").Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(_custodian, item.Id, Of(second, "Classification").Id)).StatusCode);
    }

    // ------------------------------------------------------------------ approval takes effect, and says who

    [Fact]
    public async Task Approving_a_classification_applies_it_and_logs_the_approver()
    {
        var (_, item) = await SeedTextAsync();
        var analysis = await AnalyzeOkAsync(item.Id);
        var proposal = Of(analysis, "Classification");

        var approval = await ApproveOkAsync(item.Id, proposal.Id);

        Assert.Equal("Approved", approval.Proposal.Status);
        Assert.Equal("custodian", approval.Proposal.DecidedBy);
        Assert.Equal("Report", approval.Item.Classification);
        Assert.Null(approval.DerivedItem);
        Assert.Equal("Report", (await _investigator.GetFromJsonAsync<EvidenceItemResponse>($"/api/evidence/{item.Id}", Ct))!.Classification);

        var classified = (await _investigator.GetCustodyAsync(item.Id)).Single(e => e.Action == "Classified");
        Assert.Equal("custodian", classified.Actor); // the approver, not the investigator who asked, nor "the AI"
        Assert.Equal("Report", classified.Details["category"]);
        Assert.Equal("investigator", classified.Details["proposedBy"]);
        Assert.Equal(proposal.Id.ToString(), classified.Details["proposalId"]);
        Assert.True((await _investigator.VerifyChainAsync()).IsValid);
    }

    [Fact]
    public async Task Reclassifying_logs_the_previous_category()
    {
        var (_, item) = await SeedTextAsync();
        await ApproveOkAsync(item.Id, Of(await AnalyzeOkAsync(item.Id), "Classification").Id);
        factory.Analyzer.Handler = r => ScriptedAnalyzer.Default(r) with { Category = "Invoice" };

        await ApproveOkAsync(item.Id, Of(await AnalyzeOkAsync(item.Id), "Classification").Id);

        var classified = (await _investigator.GetCustodyAsync(item.Id)).Where(e => e.Action == "Classified").ToList();
        Assert.Equal(["Report", "Invoice"], classified.Select(e => e.Details["category"]));
        Assert.Equal("Report", classified[1].Details["previous"]);
    }

    [Fact]
    public async Task Approving_a_text_redaction_creates_a_derived_item_and_leaves_the_original_untouched()
    {
        var (caseFile, item) = await SeedTextAsync();
        var proposal = Of(await AnalyzeOkAsync(item.Id), "Redaction");

        var approval = await ApproveOkAsync(item.Id, proposal.Id);

        var derived = approval.DerivedItem!;
        Assert.Equal(item.Id, derived.DerivedFromId);
        Assert.Equal("acta.redacted.txt", derived.OriginalFileName);
        Assert.NotEqual(item.Sha256, derived.Sha256);
        Assert.Equal("custodian", derived.UploadedBy);
        Assert.Equal(derived.Id, approval.Proposal.ResultEvidenceItemId);
        Assert.Equal("Redacted", approval.Item.RedactionStatus);

        // The copy has no personal data; everything else is where it was.
        var copy = Encoding.UTF8.GetString(await DownloadAsync(derived.Id));
        Assert.Equal("Acta de inspección.\nTitular: [REDACTED], DNI [REDACTED], correo [REDACTED].\nFin del acta.", copy);
        Assert.Equal(derived.Sha256, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(copy))));

        // The original is byte for byte what was uploaded (evidence is immutable).
        var original = await DownloadAsync(item.Id);
        Assert.Equal(Report, Encoding.UTF8.GetString(original));
        Assert.Equal(item.Sha256, Convert.ToHexStringLower(SHA256.HashData(original)));

        var items = (await _investigator.GetFromJsonAsync<CaseFileResponse>($"/api/case-files/{caseFile.Id}", Ct))!.Items;
        Assert.Equal(2, items.Count);
    }

    [Fact]
    public async Task A_redaction_approval_leaves_one_event_on_the_original_and_starts_the_history_of_the_copy()
    {
        var (_, item) = await SeedTextAsync();
        var proposal = Of(await AnalyzeOkAsync(item.Id), "Redaction");
        var derived = (await ApproveOkAsync(item.Id, proposal.Id)).DerivedItem!;

        var original = await _investigator.GetCustodyAsync(item.Id);
        var approved = original.Single(e => e.Action == "RedactionApproved");
        Assert.Equal("custodian", approved.Actor);
        Assert.Equal(derived.Id.ToString(), approved.Details["derivedItemId"]);
        Assert.Equal(derived.Sha256, approved.Details["derivedSha256"]);
        Assert.Equal("3", approved.Details["findings"]);
        Assert.Equal("investigator", approved.Details["proposedBy"]);

        var copy = await _investigator.GetCustodyAsync(derived.Id);
        var registered = Assert.Single(copy, e => e.EvidenceItemId == derived.Id);
        Assert.Equal("Registered", registered.Action);
        Assert.Equal("custodian", registered.Actor);
        Assert.Equal(item.Id.ToString(), registered.Details["derivedFrom"]);

        Assert.DoesNotContain(ScriptedAnalyzer.SecretName, JsonSerializer.Serialize(original.Concat(copy), Json));
        Assert.True((await _investigator.VerifyChainAsync()).IsValid);
    }

    [Fact]
    public async Task A_pdf_is_redacted_by_removing_the_text_not_by_covering_it()
    {
        factory.Analyzer.Reset();
        var caseFile = await _investigator.CreateCaseFileAsync();
        var pdf = await BuildPdfAsync("Informe sobre la nave 7.\nResponsable: Marta Vidal (12345678Z).\nSin novedad.");
        var item = await _investigator.UploadOkAsync(caseFile.Id, pdf, "informe.pdf", "application/pdf");
        var proposal = Of(await AnalyzeOkAsync(item.Id), "Redaction");

        var derived = (await ApproveOkAsync(item.Id, proposal.Id)).DerivedItem!;

        Assert.Equal("informe.redacted.pdf", derived.OriginalFileName);
        Assert.Equal("application/pdf", derived.ContentType);
        var bytes = await DownloadAsync(derived.Id);
        using var document = PdfDocument.Open(bytes);
        var text = string.Join("\n", document.GetPages().Select(p => ContentOrderTextExtractor.GetText(p)));
        Assert.Contains("Informe sobre la nave 7.", text);
        Assert.Contains("Sin novedad.", text);
        Assert.DoesNotContain("Marta", text);
        Assert.DoesNotContain("Vidal", text);
        Assert.DoesNotContain("12345678Z", text);
        Assert.NotEqual(item.Sha256, derived.Sha256);
    }

    private async Task<byte[]> BuildPdfAsync(string text)
    {
        // The redactor makes a clean PDF from text; reusing it as the "original" keeps the test independent of fonts.
        var redactor = new Evidence.Infrastructure.Analysis.TextRedactor();
        return (await redactor.RedactAsync(text, "x.pdf", "application/pdf", [], Ct)).Content;
    }

    [Fact]
    public async Task A_proposal_is_decided_once_and_concurrent_approvals_cannot_both_win()
    {
        var (_, item) = await SeedTextAsync();
        var proposal = Of(await AnalyzeOkAsync(item.Id), "Redaction");

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ApproveAsync(_custodian, item.Id, proposal.Id)));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(results.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        var caseFile = (await _investigator.GetFromJsonAsync<CaseFileResponse>($"/api/case-files/{item.CaseFileId}", Ct))!;
        Assert.Equal(2, caseFile.Items.Count); // exactly one redacted copy
        Assert.Single(await _investigator.GetCustodyAsync(item.Id), e => e.Action == "RedactionApproved");
        Assert.True((await _investigator.VerifyChainAsync()).IsValid);
    }

    [Fact]
    public async Task Approving_twice_is_a_conflict()
    {
        var (_, item) = await SeedTextAsync();
        var proposal = Of(await AnalyzeOkAsync(item.Id), "Classification");
        await ApproveOkAsync(item.Id, proposal.Id);

        var again = await ApproveAsync(_custodian, item.Id, proposal.Id);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Single(await _investigator.GetCustodyAsync(item.Id), e => e.Action == "Classified");
    }

    // ------------------------------------------------------------------ rules that still hold

    [Fact]
    public async Task A_sealed_case_file_allows_analysis_and_classification_but_no_redaction()
    {
        var (caseFile, item) = await SeedTextAsync();
        var analysis = await AnalyzeOkAsync(item.Id);
        Assert.Equal(HttpStatusCode.OK, (await _custodian.PostAsync($"/api/case-files/{caseFile.Id}/seal", null, Ct)).StatusCode);

        var redaction = await ApproveAsync(_custodian, item.Id, Of(analysis, "Redaction").Id);
        Assert.Equal(HttpStatusCode.Conflict, redaction.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(_custodian, item.Id, Of(analysis, "Classification").Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _investigator.PostAsync($"/api/evidence/{item.Id}/analysis", null, Ct)).StatusCode);

        var items = (await _investigator.GetFromJsonAsync<CaseFileResponse>($"/api/case-files/{caseFile.Id}", Ct))!.Items;
        Assert.Single(items);
    }

    [Fact]
    public async Task Content_that_cannot_be_analysed_is_a_422_and_is_not_read()
    {
        factory.Analyzer.Reset();
        var caseFile = await _investigator.CreateCaseFileAsync();
        var image = await _investigator.UploadOkAsync(caseFile.Id, RandomNumberGenerator.GetBytes(256), "photo.png", "image/png");

        var response = await _investigator.PostAsync($"/api/evidence/{image.Id}/analysis", null, Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(["Registered"], (await _investigator.GetCustodyAsync(image.Id)).Select(e => e.Action));
    }

    [Fact]
    public async Task When_the_analysis_service_fails_the_answer_is_503_and_nothing_is_proposed()
    {
        var (_, item) = await SeedTextAsync();
        factory.Analyzer.Handler = _ => throw new Evidence.Application.AnalysisUnavailableException("down");

        var response = await _investigator.PostAsync($"/api/evidence/{item.Id}/analysis", null, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Empty((await _investigator.GetFromJsonAsync<List<ProposalResponse>>($"/api/evidence/{item.Id}/proposals", Json, Ct))!);
        // The content did go out to the service, so the read is on record even though the analysis failed.
        Assert.Contains("Viewed", (await _investigator.GetCustodyAsync(item.Id)).Select(e => e.Action));
    }

    [Fact]
    public async Task A_proposal_whose_text_no_longer_matches_cannot_be_approved()
    {
        var (_, item) = await SeedTextAsync();
        var proposal = Of(await AnalyzeOkAsync(item.Id), "Redaction");
        await using (var connection = new NpgsqlConnection(factory.PostgresConnectionString))
        {
            await connection.OpenAsync(Ct);
            await using var command = new NpgsqlCommand(
                $"UPDATE analysis_proposals SET \"PayloadJson\" = jsonb_set(\"PayloadJson\", '{{textSha256}}', '\"{new string('0', 64)}\"') WHERE \"Id\" = '{proposal.Id}'",
                connection);
            await command.ExecuteNonQueryAsync(Ct);
        }

        var response = await ApproveAsync(_custodian, item.Id, proposal.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("outdated", await response.Content.ReadAsStringAsync(Ct));
        Assert.Single((await _investigator.GetFromJsonAsync<CaseFileResponse>($"/api/case-files/{item.CaseFileId}", Ct))!.Items);
    }

    [Fact]
    public async Task A_proposal_cannot_be_approved_through_another_item()
    {
        var (_, item) = await SeedTextAsync();
        var (_, other) = await SeedTextAsync(Report + " (otra copia)");
        var proposal = Of(await AnalyzeOkAsync(item.Id), "Classification");

        Assert.Equal(HttpStatusCode.NotFound, (await ApproveAsync(_custodian, other.Id, proposal.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ApproveAsync(_custodian, item.Id, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ApproveAsync(_custodian, Guid.NewGuid(), proposal.Id)).StatusCode);
    }

    [Fact]
    public async Task Anchoring_and_verification_work_with_the_new_events()
    {
        var (_, item) = await SeedTextAsync();
        var analysis = await AnalyzeOkAsync(item.Id);
        var derived = (await ApproveOkAsync(item.Id, Of(analysis, "Redaction").Id)).DerivedItem!;
        await ApproveOkAsync(item.Id, Of(analysis, "Classification").Id);

        Assert.Equal(0, (await factory.AnchorAllAsync(Ct)).Failures);

        foreach (var id in new[] { item.Id, derived.Id })
        {
            var report = await _auditor.GetFromJsonAsync<JsonElement>($"/api/verify/evidence/{id}", Ct);
            Assert.Equal("Verified", report.GetProperty("status").GetString());
        }
    }

    // ------------------------------------------------------------------ who may do what

    public static TheoryData<string, HttpStatusCode, HttpStatusCode, HttpStatusCode, HttpStatusCode> Matrix => new()
    {
        // operation, then the status for Investigator, Custodian, Auditor and no token
        { "analyze", HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized },
        { "approve", HttpStatusCode.Forbidden, HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized },
        { "list", HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Unauthorized },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Roles_decide_who_can_ask_for_an_analysis_and_who_can_approve(
        string operation, HttpStatusCode investigator, HttpStatusCode custodian, HttpStatusCode auditor, HttpStatusCode noToken)
    {
        Assert.Equal(investigator, (await InvokeAsync(operation, TestUsers.Investigator)).StatusCode);
        Assert.Equal(custodian, (await InvokeAsync(operation, TestUsers.Custodian)).StatusCode);
        Assert.Equal(auditor, (await InvokeAsync(operation, TestUsers.Auditor)).StatusCode);
        Assert.Equal(noToken, (await InvokeAsync(operation, null)).StatusCode);
    }

    private async Task<HttpResponseMessage> InvokeAsync(string operation, string? user)
    {
        var (_, item) = await SeedTextAsync(Report + Guid.NewGuid());
        var proposal = Of(await AnalyzeOkAsync(item.Id), "Classification");
        var client = user is null ? factory.Anonymous() : factory.As(user);

        return operation switch
        {
            "analyze" => await client.PostAsync($"/api/evidence/{item.Id}/analysis", null, Ct),
            "approve" => await ApproveAsync(client, item.Id, proposal.Id),
            "list" => await client.GetAsync($"/api/evidence/{item.Id}/proposals", Ct),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null),
        };
    }

    [Fact]
    public async Task A_forbidden_approval_changes_nothing()
    {
        var (_, item) = await SeedTextAsync();
        var analysis = await AnalyzeOkAsync(item.Id);

        await ApproveAsync(_investigator, item.Id, Of(analysis, "Classification").Id);
        await ApproveAsync(_auditor, item.Id, Of(analysis, "Redaction").Id);

        var fetched = (await _investigator.GetFromJsonAsync<EvidenceItemResponse>($"/api/evidence/{item.Id}", Ct))!;
        Assert.Null(fetched.Classification);
        Assert.Equal("Proposed", fetched.RedactionStatus);
        Assert.DoesNotContain((await _investigator.GetCustodyAsync(item.Id)).Select(e => e.Action), a => a is "Classified" or "RedactionApproved");
    }
}
