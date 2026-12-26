using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

[assembly: AssemblyFixture(typeof(Evidence.Api.IntegrationTests.KeycloakFixture))]

namespace Evidence.Api.IntegrationTests;

/// <summary>The demo users of <c>keycloak/realm-export.json</c>; the password of each is <c>demo</c>.</summary>
public static class TestUsers
{
    public const string Investigator = "investigator";
    public const string Custodian = "custodian";
    public const string Auditor = "auditor";
}

/// <summary>
/// One real Keycloak for the whole test run, importing the very realm file the AppHost uses. Tokens are real
/// signed JWTs, so the tests exercise issuer, audience, signature and the role mapper rather than a stub.
/// It is an assembly fixture: every test class has its own API/database, but they all share this identity provider.
/// </summary>
public sealed class KeycloakFixture : IAsyncLifetime
{
    private const string Realm = "custodychain";

    private readonly IContainer _container = new ContainerBuilder("quay.io/keycloak/keycloak:26.4")
        .WithCommand("start-dev", "--import-realm")
        .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
        .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", "admin")
        .WithResourceMapping(
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "keycloak", "realm-export.json")),
            FilePath.Of("/opt/keycloak/data/import/realm-export.json"))
        .WithPortBinding(8080, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request
            .ForPort(8080)
            .ForPath($"/realms/{Realm}/.well-known/openid-configuration")))
        .Build();

    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Expires)> _tokens = new();
    private readonly HttpClient _http = new();
    private readonly SemaphoreSlim _signIn = new(1, 1);

    /// <summary>The base URL tokens are requested from. It must equal the one the API uses: it becomes the issuer.</summary>
    public string BaseUrl => $"http://{_container.Hostname}:{_container.GetMappedPublicPort(8080)}";

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        // Sign every demo user in once, one after the other. Keycloak rehashes an imported password the first time
        // it is used, and concurrent first logins of the same user can fail with "Invalid user credentials".
        // This also fails fast, with a clear message, if the realm file is broken.
        foreach (var user in new[] { TestUsers.Investigator, TestUsers.Custodian, TestUsers.Auditor })
        {
            await GetTokenAsync(user, CancellationToken.None);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _container.DisposeAsync();
    }

    /// <summary>Password-grant access token for a demo user, cached until shortly before it expires.</summary>
    public async Task<string> GetTokenAsync(string username, CancellationToken ct)
    {
        if (_tokens.TryGetValue(username, out var cached) && cached.Expires > DateTimeOffset.UtcNow.AddMinutes(2))
        {
            return cached.Token;
        }

        await _signIn.WaitAsync(ct);
        try
        {
            return await SignInAsync(username, ct);
        }
        finally
        {
            _signIn.Release();
        }
    }

    private async Task<string> SignInAsync(string username, CancellationToken ct)
    {
        if (_tokens.TryGetValue(username, out var cached) && cached.Expires > DateTimeOffset.UtcNow.AddMinutes(2))
        {
            return cached.Token; // another caller refreshed it while this one waited
        }

        var response = await _http.PostAsync(
            $"{BaseUrl}/realms/{Realm}/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "password",
                ["client_id"] = "custodychain-dev",
                ["username"] = username,
                ["password"] = "demo",
            }),
            ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Keycloak refused the token request for '{username}': {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(ct)}");
        }

        var token = (await response.Content.ReadFromJsonAsync<TokenResponse>(ct))!;
        _tokens[username] = (token.AccessToken, DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn));
        return token.AccessToken;
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}

/// <summary>Adds a fresh-enough bearer token to every request, so long-lived test clients never expire.</summary>
internal sealed class BearerTokenHandler(KeycloakFixture keycloak, string username) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Authorization = new("Bearer", await keycloak.GetTokenAsync(username, ct));
        return await base.SendAsync(request, ct);
    }
}
