using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Evidence.Api.Endpoints;

namespace Evidence.Api.IntegrationTests;

/// <summary>The two read models the front-end needs: the case file list and the approver's inbox.</summary>
public sealed class ListingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _investigator = factory.As(TestUsers.Investigator);
    private readonly HttpClient _custodian = factory.As(TestUsers.Custodian);
    private readonly HttpClient _auditor = factory.As(TestUsers.Auditor);

    [Fact]
    public async Task The_case_file_list_shows_newest_first_with_item_counts_and_no_items()
    {
        var older = await _investigator.CreateCaseFileAsync("Listing older");
        var newer = await _investigator.CreateCaseFileAsync("Listing newer");
        await _investigator.UploadOkAsync(newer.Id, Encoding.UTF8.GetBytes("a " + Guid.NewGuid()), "a.txt", "text/plain");

        var list = (await _auditor.GetFromJsonAsync<List<CaseFileSummaryResponse>>("/api/case-files", Json, Ct))!;

        var newerRow = Assert.Single(list, c => c.Id == newer.Id);
        Assert.Equal(1, newerRow.ItemCount);
        Assert.Equal("Open", newerRow.Status);
        Assert.Equal(newer.Reference, newerRow.Reference);
        Assert.True(list.FindIndex(c => c.Id == newer.Id) < list.FindIndex(c => c.Id == older.Id));
    }

    [Fact]
    public async Task The_case_file_list_honours_the_limit()
    {
        await _investigator.CreateCaseFileAsync("Limit 1");
        await _investigator.CreateCaseFileAsync("Limit 2");

        var list = (await _auditor.GetFromJsonAsync<List<CaseFileSummaryResponse>>("/api/case-files?limit=1", Json, Ct))!;

        Assert.Single(list);
    }

    [Theory]
    [InlineData("/api/case-files")]
    [InlineData("/api/proposals/pending")]
    public async Task Listings_need_a_signed_in_user(string url) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.Anonymous().GetAsync(url, Ct)).StatusCode);

    [Fact]
    public async Task The_inbox_lists_pending_proposals_with_their_file_and_case_and_drops_decided_ones()
    {
        factory.Analyzer.Reset();
        var caseFile = await _investigator.CreateCaseFileAsync("Inbox case");
        var item = await _investigator.UploadOkAsync(
            caseFile.Id, Encoding.UTF8.GetBytes("Titular DNI 12345678Z " + Guid.NewGuid()), "inbox.txt", "text/plain");
        var analysis = (await (await _investigator.PostAsync($"/api/evidence/{item.Id}/analysis", null, Ct))
            .Content.ReadFromJsonAsync<AnalysisResponse>(Json, Ct))!;
        var classification = Assert.Single(analysis.Proposals, p => p.Kind == "Classification");

        var inbox = await InboxAsync();
        var rows = inbox.Where(r => r.Proposal.EvidenceItemId == item.Id).ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r =>
        {
            Assert.Equal("inbox.txt", r.FileName);
            Assert.Equal(caseFile.Reference, r.CaseReference);
            Assert.Equal("Inbox case", r.CaseTitle);
            Assert.Equal(caseFile.Id, r.CaseFileId);
            Assert.Equal("Pending", r.Proposal.Status);
        });

        var approved = await _custodian.PostAsync($"/api/evidence/{item.Id}/proposals/{classification.Id}/approve", null, Ct);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        var after = (await InboxAsync()).Where(r => r.Proposal.EvidenceItemId == item.Id).ToList();
        Assert.Equal("Redaction", Assert.Single(after).Proposal.Kind);
    }

    private async Task<List<InboxProposalResponse>> InboxAsync() =>
        (await _custodian.GetFromJsonAsync<List<InboxProposalResponse>>("/api/proposals/pending", Json, Ct))!;
}
