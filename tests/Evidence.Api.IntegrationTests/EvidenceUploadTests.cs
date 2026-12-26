using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Evidence.Api.Endpoints;

namespace Evidence.Api.IntegrationTests;

public sealed partial class EvidenceUploadTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly HttpClient _client = factory.As(TestUsers.Investigator);

    private async Task<CaseFileResponse> CreateCaseFileAsync(string title = "Inspection 2027/42")
    {
        var response = await _client.PostAsJsonAsync("/api/case-files", new CreateCaseFileRequest(title), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CaseFileResponse>(Ct))!;
    }

    private Task<HttpResponseMessage> UploadAsync(
        Guid caseFileId, byte[] content, string fileName = "report.pdf", string? clientHash = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent("ignored form field"), "note" },
            { new ByteArrayContent(content) { Headers = { ContentType = new("application/pdf") } }, "file", fileName },
        };
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/case-files/{caseFileId}/evidence") { Content = form };
        if (clientHash is not null)
        {
            request.Headers.Add(EvidenceEndpoints.ClientHashHeader, clientHash);
        }

        return _client.SendAsync(request, Ct);
    }

    private static string Sha256Hex(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    [Fact]
    public async Task Create_case_file_returns_a_formatted_reference()
    {
        var created = await CreateCaseFileAsync();

        Assert.Matches(ReferencePattern(), created.Reference);
        Assert.Equal("Open", created.Status);
        Assert.Empty(created.Items);
    }

    [Fact]
    public async Task Create_case_file_requires_a_title()
    {
        var response = await _client.PostAsJsonAsync("/api/case-files", new CreateCaseFileRequest(" "), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upload_stores_the_blob_and_records_the_server_computed_hash()
    {
        var caseFile = await CreateCaseFileAsync();
        var content = RandomNumberGenerator.GetBytes(5 * 1024 * 1024);

        var response = await UploadAsync(caseFile.Id, content);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var item = (await response.Content.ReadFromJsonAsync<EvidenceItemResponse>(Ct))!;
        Assert.Equal(Sha256Hex(content), item.Sha256);
        Assert.Equal(content.Length, item.SizeBytes);
        Assert.Equal("report.pdf", item.OriginalFileName);
        Assert.Equal("application/pdf", item.ContentType);

        var container = factory.Blobs.GetBlobContainerClient($"case-{caseFile.Id:N}");
        var blob = container.GetBlobClient(item.Sha256);
        Assert.True(await blob.ExistsAsync(Ct));
        Assert.Equal(content.Length, (await blob.GetPropertiesAsync(cancellationToken: Ct)).Value.ContentLength);

        // The temporary upload blob must not be left behind.
        await foreach (var leftover in container.GetBlobsAsync(Azure.Storage.Blobs.Models.BlobTraits.None, Azure.Storage.Blobs.Models.BlobStates.None, "incoming/", Ct))
        {
            Assert.Fail($"Leftover temp blob {leftover.Name}");
        }

        var fetched = await _client.GetFromJsonAsync<CaseFileResponse>($"/api/case-files/{caseFile.Id}", Ct);
        Assert.Equal(item.Id, Assert.Single(fetched!.Items).Id);
    }

    [Fact]
    public async Task Uploading_the_same_file_twice_in_one_case_file_returns_409_problem_details()
    {
        var caseFile = await CreateCaseFileAsync();
        var content = RandomNumberGenerator.GetBytes(1024);
        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(caseFile.Id, content)).StatusCode);

        var duplicate = await UploadAsync(caseFile.Id, content, "renamed.pdf");

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("application/problem+json", duplicate.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await duplicate.Content.ReadAsStringAsync(Ct));
        Assert.Equal(409, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Duplicate evidence", problem.RootElement.GetProperty("title").GetString());

        // The original is still intact and nothing new was recorded.
        var fetched = await _client.GetFromJsonAsync<CaseFileResponse>($"/api/case-files/{caseFile.Id}", Ct);
        var item = Assert.Single(fetched!.Items);
        Assert.True(await factory.Blobs.GetBlobContainerClient($"case-{caseFile.Id:N}")
            .GetBlobClient(item.Sha256).ExistsAsync(Ct));
    }

    [Fact]
    public async Task The_same_file_can_be_registered_in_different_case_files()
    {
        var content = RandomNumberGenerator.GetBytes(1024);
        var first = await CreateCaseFileAsync();
        var second = await CreateCaseFileAsync();

        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(first.Id, content)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(second.Id, content)).StatusCode);
    }

    [Fact]
    public async Task Concurrent_uploads_of_the_same_file_register_it_only_once()
    {
        var caseFile = await CreateCaseFileAsync();
        var content = RandomNumberGenerator.GetBytes(256 * 1024);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => UploadAsync(caseFile.Id, content, $"f{i}.pdf")));

        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(3, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var fetched = await _client.GetFromJsonAsync<CaseFileResponse>($"/api/case-files/{caseFile.Id}", Ct);
        Assert.Single(fetched!.Items);
    }

    [Fact]
    public async Task A_correct_client_hash_is_accepted_and_a_wrong_one_is_rejected_with_422()
    {
        var caseFile = await CreateCaseFileAsync();
        var content = RandomNumberGenerator.GetBytes(2048);

        var wrong = await UploadAsync(caseFile.Id, content, clientHash: new string('0', 64));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<CaseFileResponse>($"/api/case-files/{caseFile.Id}", Ct))!.Items);
        Assert.False(await factory.Blobs.GetBlobContainerClient($"case-{caseFile.Id:N}")
            .GetBlobClient(Sha256Hex(content)).ExistsAsync(Ct));

        var right = await UploadAsync(caseFile.Id, content, clientHash: Sha256Hex(content));
        Assert.Equal(HttpStatusCode.Created, right.StatusCode);
    }

    [Fact]
    public async Task Upload_to_an_unknown_case_file_returns_404() =>
        Assert.Equal(HttpStatusCode.NotFound, (await UploadAsync(Guid.NewGuid(), [1, 2, 3])).StatusCode);

    [Fact]
    public async Task Get_unknown_case_file_returns_404() =>
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/case-files/{Guid.NewGuid()}", Ct)).StatusCode);

    [Fact]
    public async Task Multipart_body_without_a_file_returns_400()
    {
        var caseFile = await CreateCaseFileAsync();
        var form = new MultipartFormDataContent { { new StringContent("just a field"), "note" } };

        var response = await _client.PostAsync($"/api/case-files/{caseFile.Id}/evidence", form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Non_multipart_request_returns_400()
    {
        var caseFile = await CreateCaseFileAsync();

        var response = await _client.PostAsync(
            $"/api/case-files/{caseFile.Id}/evidence", new ByteArrayContent([1, 2, 3]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [GeneratedRegex(@"^CF-\d{4}-\d{6}$")]
    private static partial Regex ReferencePattern();
}
