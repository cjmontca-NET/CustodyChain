using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Evidence.Api.Endpoints;

namespace Evidence.Api.IntegrationTests;

/// <summary>
/// Phase 5: real Keycloak tokens against the real API. The role matrix of AGENTS.md section 6 is checked
/// endpoint by endpoint, and the custody log must carry the signed-in user, not a placeholder.
/// </summary>
public sealed class AuthorizationTests(ApiFactory factory, KeycloakFixture keycloak) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly HttpClient _investigator = factory.As(TestUsers.Investigator);
    private readonly HttpClient _custodian = factory.As(TestUsers.Custodian);

    private HttpClient ClientFor(string? user) => user is null ? factory.Anonymous() : factory.As(user);

    // ------------------------------------------------------------------ the role matrix

    // operation, then the expected status for Investigator, Custodian, Auditor and no token at all.
    public static TheoryData<string, HttpStatusCode, HttpStatusCode, HttpStatusCode, HttpStatusCode> Matrix => new()
    {
        { "create-case", HttpStatusCode.Created, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized },
        { "upload", HttpStatusCode.Created, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized },
        { "content", HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized },
        { "transfer", HttpStatusCode.Forbidden, HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized },
        { "seal", HttpStatusCode.Forbidden, HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized },
        { "get-case", HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Unauthorized },
        { "get-evidence", HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Unauthorized },
        { "custody-log", HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Unauthorized },
        { "chain-verify", HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Unauthorized },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Each_endpoint_allows_exactly_the_roles_of_the_spec(
        string operation, HttpStatusCode investigator, HttpStatusCode custodian, HttpStatusCode auditor, HttpStatusCode noToken)
    {
        Assert.Equal(investigator, (await InvokeAsync(operation, TestUsers.Investigator)).StatusCode);
        Assert.Equal(custodian, (await InvokeAsync(operation, TestUsers.Custodian)).StatusCode);
        Assert.Equal(auditor, (await InvokeAsync(operation, TestUsers.Auditor)).StatusCode);
        Assert.Equal(noToken, (await InvokeAsync(operation, null)).StatusCode);
    }

    /// <summary>Seeds a fresh case file with one item (as the investigator) and calls the operation as <paramref name="user"/>.</summary>
    private async Task<HttpResponseMessage> InvokeAsync(string operation, string? user)
    {
        var caseFile = await _investigator.CreateCaseFileAsync();
        var item = await _investigator.UploadOkAsync(caseFile.Id, RandomNumberGenerator.GetBytes(128));
        var client = ClientFor(user);

        return operation switch
        {
            "create-case" => await client.PostAsJsonAsync("/api/case-files", new CreateCaseFileRequest("Case"), Ct),
            "upload" => await client.UploadAsync(caseFile.Id, RandomNumberGenerator.GetBytes(128)),
            "content" => await client.GetAsync($"/api/evidence/{item.Id}/content", Ct),
            "transfer" => await client.PostAsJsonAsync($"/api/evidence/{item.Id}/transfer", new TransferRequest("someone-else"), Ct),
            "seal" => await client.PostAsync($"/api/case-files/{caseFile.Id}/seal", null, Ct),
            "get-case" => await client.GetAsync($"/api/case-files/{caseFile.Id}", Ct),
            "get-evidence" => await client.GetAsync($"/api/evidence/{item.Id}", Ct),
            "custody-log" => await client.GetAsync($"/api/evidence/{item.Id}/custody", Ct),
            "chain-verify" => await client.GetAsync("/api/custody/verify", Ct),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null),
        };
    }

    [Fact]
    public async Task A_denied_request_has_no_side_effects()
    {
        var caseFile = await _investigator.CreateCaseFileAsync();
        var item = await _investigator.UploadOkAsync(caseFile.Id, RandomNumberGenerator.GetBytes(128));
        var before = (await _investigator.GetCustodyAsync(item.Id)).Count;

        var auditor = factory.As(TestUsers.Auditor);
        await auditor.GetAsync($"/api/evidence/{item.Id}/content", Ct);
        await auditor.PostAsJsonAsync($"/api/evidence/{item.Id}/transfer", new TransferRequest("someone-else"), Ct);
        await auditor.PostAsync($"/api/case-files/{caseFile.Id}/seal", null, Ct);
        await factory.Anonymous().GetAsync($"/api/evidence/{item.Id}/content", Ct);

        // A forbidden download must not leave a Downloaded event, and nothing may have changed hands.
        Assert.Equal(before, (await _investigator.GetCustodyAsync(item.Id)).Count);
        var fetched = await _investigator.GetFromJsonAsync<EvidenceItemResponse>($"/api/evidence/{item.Id}", Ct);
        Assert.Equal(TestUsers.Investigator, fetched!.CurrentCustodian);
        Assert.Equal("Open", (await _investigator.GetFromJsonAsync<CaseFileResponse>($"/api/case-files/{caseFile.Id}", Ct))!.Status);
    }

    // ------------------------------------------------------------------ the actor

    [Fact]
    public async Task The_custody_log_records_the_signed_in_user_of_every_action()
    {
        var caseFile = await _investigator.CreateCaseFileAsync();
        var item = await _investigator.UploadOkAsync(caseFile.Id, RandomNumberGenerator.GetBytes(128));
        await _investigator.GetAsync($"/api/evidence/{item.Id}/content", Ct);
        await _custodian.GetAsync($"/api/evidence/{item.Id}/content?preview=true", Ct);
        await _custodian.PostAsJsonAsync($"/api/evidence/{item.Id}/transfer", new TransferRequest("evidence-room-2"), Ct);
        await _custodian.PostAsync($"/api/case-files/{caseFile.Id}/seal", null, Ct);

        var events = await factory.As(TestUsers.Auditor).GetCustodyAsync(item.Id);

        Assert.Equal(
            [
                ("Registered", "investigator"),
                ("Downloaded", "investigator"),
                ("Viewed", "custodian"),
                ("Transferred", "custodian"),
                ("Sealed", "custodian"),
            ],
            events.Select(e => (e.Action, e.Actor)));
        Assert.Equal("investigator", (await _investigator.GetFromJsonAsync<CaseFileResponse>($"/api/case-files/{caseFile.Id}", Ct))!.CreatedBy);
        Assert.True((await _investigator.VerifyChainAsync()).IsValid);
    }

    // ------------------------------------------------------------------ tokens

    [Fact]
    public async Task Garbage_and_tampered_tokens_are_rejected()
    {
        var real = await keycloak.GetTokenAsync(TestUsers.Custodian, Ct);
        // Same header and payload (custodian, with its roles) but a different signature.
        var forged = real[..^6] + (real[^6] == 'A' ? "BBBBBB" : "AAAAAA");

        foreach (var token in new[] { "not-a-jwt", "a.b.c", forged })
        {
            using var client = factory.Anonymous();
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            var response = await client.GetAsync("/api/custody/verify", Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task Failures_are_RFC_9457_problem_details()
    {
        var unauthorized = await factory.Anonymous().GetAsync("/api/custody/verify", Ct);
        var forbidden = await factory.As(TestUsers.Auditor).GetAsync($"/api/evidence/{Guid.NewGuid()}/content", Ct);

        foreach (var (response, status) in new[] { (unauthorized, 401), (forbidden, 403) })
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.Equal(status, body.RootElement.GetProperty("status").GetInt32());
        }
    }

    // ------------------------------------------------------------------ what stays open

    [Fact]
    public async Task Verification_is_anonymous_by_default()
    {
        var caseFile = await _investigator.CreateCaseFileAsync();
        var item = await _investigator.UploadOkAsync(caseFile.Id, RandomNumberGenerator.GetBytes(128));
        var anonymous = factory.Anonymous();

        var byId = await anonymous.GetAsync($"/api/verify/evidence/{item.Id}", Ct);
        var byFile = await anonymous.PostAsync("/api/verify/file", new MultipartFormDataContent
        {
            { new ByteArrayContent(RandomNumberGenerator.GetBytes(64)), "file", "unknown.bin" },
        }, Ct);

        Assert.Equal(HttpStatusCode.OK, byId.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byFile.StatusCode);
    }

    [Fact]
    public async Task Item_verification_can_be_restricted_to_signed_in_users_but_checking_a_file_stays_public()
    {
        var caseFile = await _investigator.CreateCaseFileAsync();
        var item = await _investigator.UploadOkAsync(caseFile.Id, RandomNumberGenerator.GetBytes(128));

        using var restricted = factory.WithWebHostBuilder(b => b.UseSetting("Verification:AllowAnonymous", "false"));
        using var anonymous = restricted.CreateClient();
        using var auditor = restricted.CreateDefaultClient(new BearerTokenHandler(keycloak, TestUsers.Auditor));

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/verify/evidence/{item.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await auditor.GetAsync($"/api/verify/evidence/{item.Id}", Ct)).StatusCode);

        var file = new MultipartFormDataContent { { new ByteArrayContent(RandomNumberGenerator.GetBytes(64)), "file", "x.bin" } };
        Assert.Equal(HttpStatusCode.OK, (await anonymous.PostAsync("/api/verify/file", file, Ct)).StatusCode);
    }

    [Fact]
    public async Task Health_and_the_API_description_need_no_token_and_the_description_offers_bearer_auth()
    {
        var anonymous = factory.Anonymous();

        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health", Ct)).StatusCode);
        var openApi = await anonymous.GetAsync("/openapi/v1.json", Ct);
        Assert.Equal(HttpStatusCode.OK, openApi.StatusCode);
        Assert.Contains("\"bearer\"", await openApi.Content.ReadAsStringAsync(Ct));
    }

    // ------------------------------------------------------------------ the realm itself

    [Theory]
    [InlineData(TestUsers.Investigator, "Investigator")]
    [InlineData(TestUsers.Custodian, "Custodian")]
    [InlineData(TestUsers.Auditor, "Auditor")]
    public async Task Each_demo_user_carries_one_role_the_audience_and_a_readable_name(string user, string role)
    {
        var token = await keycloak.GetTokenAsync(user, Ct);
        var payload = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var claims = JsonDocument.Parse(Convert.FromBase64String(payload));

        Assert.Equal(user, claims.RootElement.GetProperty("preferred_username").GetString());
        Assert.Equal([role], claims.RootElement.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal("custodychain-api", claims.RootElement.GetProperty("aud").GetString());
    }
}
