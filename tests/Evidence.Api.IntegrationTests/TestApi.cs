using System.Net;
using System.Net.Http.Json;
using Evidence.Api.Endpoints;
using Evidence.Domain;

namespace Evidence.Api.IntegrationTests;

/// <summary>Small helpers shared by the custody tests.</summary>
internal static class TestApi
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<CaseFileResponse> CreateCaseFileAsync(this HttpClient client, string title = "Case")
    {
        var response = await client.PostAsJsonAsync("/api/case-files", new CreateCaseFileRequest(title), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CaseFileResponse>(Ct))!;
    }

    public static Task<HttpResponseMessage> UploadAsync(
        this HttpClient client, Guid caseFileId, byte[] content, string fileName = "report.pdf",
        string contentType = "application/pdf")
    {
        var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(content) { Headers = { ContentType = new(contentType) } }, "file", fileName },
        };
        return client.PostAsync($"/api/case-files/{caseFileId}/evidence", form, Ct);
    }

    public static async Task<EvidenceItemResponse> UploadOkAsync(this HttpClient client, Guid caseFileId, byte[] content)
    {
        var response = await client.UploadAsync(caseFileId, content);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<EvidenceItemResponse>(Ct))!;
    }

    public static async Task<EvidenceItemResponse> UploadOkAsync(
        this HttpClient client, Guid caseFileId, byte[] content, string fileName, string contentType)
    {
        var response = await client.UploadAsync(caseFileId, content, fileName, contentType);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<EvidenceItemResponse>(Ct))!;
    }

    public static async Task<List<CustodyEventResponse>> GetCustodyAsync(this HttpClient client, Guid evidenceId) =>
        (await client.GetFromJsonAsync<List<CustodyEventResponse>>($"/api/evidence/{evidenceId}/custody", Ct))!;

    public static async Task<ChainVerification> VerifyChainAsync(this HttpClient client) =>
        (await client.GetFromJsonAsync<ChainVerification>("/api/custody/verify", Ct))!;
}
