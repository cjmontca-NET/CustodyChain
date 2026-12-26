using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Evidence.Api.Endpoints;
using Npgsql;

namespace Evidence.Api.IntegrationTests;

public sealed class CustodyLogTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly HttpClient _client = factory.As(TestUsers.Investigator);
    private readonly HttpClient _custodian = factory.As(TestUsers.Custodian);

    private static string Sha256Hex(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private async Task<(CaseFileResponse Case, EvidenceItemResponse Item, byte[] Content)> NewItemAsync(int size = 1024)
    {
        var caseFile = await _client.CreateCaseFileAsync();
        var content = RandomNumberGenerator.GetBytes(size);
        return (caseFile, await _client.UploadOkAsync(caseFile.Id, content), content);
    }

    // ---- Registered ----------------------------------------------------------------------------

    [Fact]
    public async Task Upload_records_a_registered_event_with_the_file_details()
    {
        var (caseFile, item, content) = await NewItemAsync(2048);

        var events = await _client.GetCustodyAsync(item.Id);

        var e = Assert.Single(events);
        Assert.Equal("Registered", e.Action);
        Assert.Equal(item.Id, e.EvidenceItemId);
        Assert.Equal(caseFile.Id, e.CaseFileId);
        Assert.Equal("investigator", e.Actor);
        Assert.Equal(Sha256Hex(content), e.Details["sha256"]);
        Assert.Equal("2048", e.Details["sizeBytes"]);
        Assert.Equal("report.pdf", e.Details["fileName"]);
        Assert.Equal(64, e.Hash.Length);
        Assert.True(e.Sequence >= 1);
    }

    [Fact]
    public async Task Rejected_uploads_leave_no_custody_event_behind()
    {
        var (caseFile, item, content) = await NewItemAsync();

        var duplicate = await _client.UploadAsync(caseFile.Id, content);

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Single(await _client.GetCustodyAsync(item.Id));
        Assert.True((await _client.VerifyChainAsync()).IsValid);
    }

    // ---- content: Downloaded / Viewed / Range -----------------------------------------------------

    [Fact]
    public async Task Download_streams_the_exact_bytes_and_records_a_downloaded_event()
    {
        var (_, item, content) = await NewItemAsync(100_000);

        var response = await _client.GetAsync($"/api/evidence/{item.Id}/content", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(content, await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal($"\"{item.Sha256}\"", response.Headers.ETag?.Tag);
        Assert.Contains("bytes", response.Headers.AcceptRanges);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("report.pdf", response.Content.Headers.ContentDisposition?.FileName);

        var events = await _client.GetCustodyAsync(item.Id);
        Assert.Equal(["Registered", "Downloaded"], events.Select(e => e.Action));
        Assert.Equal(item.Sha256, events[1].Details["sha256"]);
    }

    [Fact]
    public async Task Preview_records_a_viewed_event_and_is_served_inline()
    {
        var (_, item, content) = await NewItemAsync();

        var response = await _client.GetAsync($"/api/evidence/{item.Id}/content?preview=true", Ct);

        Assert.Equal(content, await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.NotEqual("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(["Registered", "Viewed"], (await _client.GetCustodyAsync(item.Id)).Select(e => e.Action));
    }

    [Fact]
    public async Task Range_requests_are_supported_and_only_the_first_chunk_is_logged()
    {
        var (_, item, content) = await NewItemAsync(10_000);

        async Task<HttpResponseMessage> GetRange(long from, long to)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"/api/evidence/{item.Id}/content")
            {
                Headers = { Range = new RangeHeaderValue(from, to) },
            };
            return await _client.SendAsync(request, Ct);
        }

        var first = await GetRange(0, 99);
        Assert.Equal(HttpStatusCode.PartialContent, first.StatusCode);
        Assert.Equal(content[..100], await first.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal(10_000, first.Content.Headers.ContentRange?.Length);

        var middle = await GetRange(5_000, 5_099);
        Assert.Equal(HttpStatusCode.PartialContent, middle.StatusCode);
        Assert.Equal(content[5_000..5_100], await middle.Content.ReadAsByteArrayAsync(Ct));

        var tail = await GetRange(9_000, 9_999);
        Assert.Equal(content[9_000..], await tail.Content.ReadAsByteArrayAsync(Ct));

        // Registered + one Downloaded for the range that started at byte 0; seeks did not add events.
        Assert.Equal(["Registered", "Downloaded"], (await _client.GetCustodyAsync(item.Id)).Select(e => e.Action));
    }

    [Fact]
    public async Task Conditional_requests_do_not_create_events()
    {
        var (_, item, _) = await NewItemAsync();
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/evidence/{item.Id}/content");
        request.Headers.IfNoneMatch.Add(new EntityTagHeaderValue($"\"{item.Sha256}\""));

        var response = await _client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
        Assert.Single(await _client.GetCustodyAsync(item.Id));
    }

    [Fact]
    public async Task Metadata_endpoints_and_listing_do_not_create_events()
    {
        var (caseFile, item, _) = await NewItemAsync();

        await _client.GetAsync($"/api/evidence/{item.Id}", Ct);
        await _client.GetAsync($"/api/case-files/{caseFile.Id}", Ct);

        Assert.Single(await _client.GetCustodyAsync(item.Id));
    }

    // ---- transfer / seal -------------------------------------------------------------------------

    [Fact]
    public async Task Transfer_changes_the_custodian_and_logs_it()
    {
        var (_, item, _) = await NewItemAsync();
        Assert.Equal("investigator", item.CurrentCustodian);

        var response = await _custodian.PostAsJsonAsync($"/api/evidence/{item.Id}/transfer", new TransferRequest("carlos"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("carlos", (await response.Content.ReadFromJsonAsync<EvidenceItemResponse>(Ct))!.CurrentCustodian);
        var fetched = await _client.GetFromJsonAsync<EvidenceItemResponse>($"/api/evidence/{item.Id}", Ct);
        Assert.Equal("carlos", fetched!.CurrentCustodian);

        var transferred = (await _client.GetCustodyAsync(item.Id))[1];
        Assert.Equal("Transferred", transferred.Action);
        Assert.Equal("investigator", transferred.Details["from"]);
        Assert.Equal("carlos", transferred.Details["to"]);
    }

    [Fact]
    public async Task Invalid_transfers_are_rejected_without_events()
    {
        var (_, item, _) = await NewItemAsync();

        var same = await _custodian.PostAsJsonAsync($"/api/evidence/{item.Id}/transfer", new TransferRequest("investigator"), Ct);
        var blank = await _custodian.PostAsJsonAsync($"/api/evidence/{item.Id}/transfer", new TransferRequest("  "), Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, same.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        Assert.Single(await _client.GetCustodyAsync(item.Id));
    }

    [Fact]
    public async Task Sealing_logs_a_case_level_event_visible_in_each_item_log_and_blocks_uploads()
    {
        var (caseFile, item, content) = await NewItemAsync();

        var seal = await _custodian.PostAsync($"/api/case-files/{caseFile.Id}/seal", null, Ct);
        Assert.Equal(HttpStatusCode.OK, seal.StatusCode);
        Assert.Equal("Sealed", (await seal.Content.ReadFromJsonAsync<CaseFileResponse>(Ct))!.Status);

        // Rule 3: nothing new goes in...
        var upload = await _client.UploadAsync(caseFile.Id, RandomNumberGenerator.GetBytes(64));
        Assert.Equal(HttpStatusCode.Conflict, upload.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _custodian.PostAsync($"/api/case-files/{caseFile.Id}/seal", null, Ct)).StatusCode);

        // ...but viewing is still allowed, and logged.
        var view = await _client.GetAsync($"/api/evidence/{item.Id}/content?preview=true", Ct);
        Assert.Equal(content, await view.Content.ReadAsByteArrayAsync(Ct));

        var events = await _client.GetCustodyAsync(item.Id);
        Assert.Equal(["Registered", "Sealed", "Viewed"], events.Select(e => e.Action));
        Assert.Null(events[1].EvidenceItemId);
        Assert.Equal("1", events[1].Details["evidenceCount"]);
    }

    [Fact]
    public async Task Concurrent_seals_produce_a_single_sealed_event()
    {
        var (caseFile, item, _) = await NewItemAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => _custodian.PostAsync($"/api/case-files/{caseFile.Id}/seal", null, Ct)));

        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(results.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Single((await _client.GetCustodyAsync(item.Id)), e => e.Action == "Sealed");
    }

    [Fact]
    public async Task Unknown_evidence_returns_404_everywhere()
    {
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/evidence/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/evidence/{id}/content", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/evidence/{id}/custody", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _custodian.PostAsJsonAsync($"/api/evidence/{id}/transfer", new TransferRequest("x"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _custodian.PostAsync($"/api/case-files/{id}/seal", null, Ct)).StatusCode);
    }

    // ---- the chain -------------------------------------------------------------------------------

    [Fact]
    public async Task The_log_is_ordered_and_hash_linked_and_the_whole_chain_verifies()
    {
        var (_, item, _) = await NewItemAsync();
        await _client.GetAsync($"/api/evidence/{item.Id}/content", Ct);
        await _custodian.PostAsJsonAsync($"/api/evidence/{item.Id}/transfer", new TransferRequest("carlos"), Ct);
        await _client.GetAsync($"/api/evidence/{item.Id}/content?preview=true", Ct);

        var events = await _client.GetCustodyAsync(item.Id);

        Assert.Equal(["Registered", "Downloaded", "Transferred", "Viewed"], events.Select(e => e.Action));
        Assert.Equal(events.OrderBy(e => e.Sequence).Select(e => e.Sequence), events.Select(e => e.Sequence));
        Assert.All(events.Zip(events.Skip(1)), pair => Assert.True(pair.Second.Sequence > pair.First.Sequence));

        var verification = await _client.VerifyChainAsync();
        Assert.True(verification.IsValid);
        Assert.True(verification.EventsChecked >= events.Count);
    }

    [Fact]
    public async Task Concurrent_writers_produce_a_gapless_linear_chain()
    {
        var caseFile = await _client.CreateCaseFileAsync();

        var uploads = await Task.WhenAll(Enumerable.Range(0, 12)
            .Select(_ => _client.UploadOkAsync(caseFile.Id, RandomNumberGenerator.GetBytes(512))));
        await Task.WhenAll(uploads.Select(u =>
            _custodian.PostAsJsonAsync($"/api/evidence/{u.Id}/transfer", new TransferRequest("carlos"), Ct)));

        var events = (await Task.WhenAll(uploads.Select(u => _client.GetCustodyAsync(u.Id)))).SelectMany(e => e).ToList();
        Assert.Equal(24, events.Count);
        Assert.Equal(24, events.Select(e => e.Sequence).Distinct().Count());
        Assert.Equal(24, events.Select(e => e.PreviousHash).Distinct().Count()); // nobody forked the chain

        // SequenceGap / PreviousHashMismatch would show up here.
        Assert.True((await _client.VerifyChainAsync()).IsValid);
    }

    // ---- database-level append-only ----------------------------------------------------------------

    [Theory]
    [InlineData("UPDATE custody_events SET \"Actor\" = 'mallory'")]
    [InlineData("DELETE FROM custody_events")]
    [InlineData("TRUNCATE custody_events")]
    public async Task The_database_refuses_to_update_delete_or_truncate_custody_events(string sql)
    {
        await NewItemAsync(); // make sure there is at least one row

        await using var connection = new NpgsqlConnection(factory.PostgresConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);

        var ex = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.IntegrityConstraintViolation, ex.SqlState);
        Assert.Contains("append-only", ex.MessageText);
        Assert.True((await _client.VerifyChainAsync()).IsValid);
    }
}
