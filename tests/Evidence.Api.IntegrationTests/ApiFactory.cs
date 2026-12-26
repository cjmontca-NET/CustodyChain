using Azure.Storage.Blobs;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Evidence.Application;
using Evidence.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.Azurite;
using Testcontainers.PostgreSql;

namespace Evidence.Api.IntegrationTests;

/// <summary>
/// Boots the real API against throw-away PostgreSQL, Azurite and Anvil (local EVM node) containers, and the
/// shared Keycloak that issues the tokens.
/// </summary>
public sealed class ApiFactory(KeycloakFixture keycloak) : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Anvil's first well-known development account (public, worthless outside a local node).</summary>
    public const string AnvilPrivateKey = "0xac0974bec39a17e36ba4a6b4d238ff944bacb478cbed5efcae784d7bf4f2ff80";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly AzuriteContainer _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:latest")
        .WithCommand("--skipApiVersionCheck")
        .Build();
    private readonly IContainer _anvil = new ContainerBuilder("ghcr.io/foundry-rs/foundry:latest")
        .WithEntrypoint("anvil")
        .WithCommand("--host", "0.0.0.0")
        .WithPortBinding(8545, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Listening on"))
        .Build();

    /// <summary>The AI behind the analysis endpoint. The real Analysis API is covered by its own tests.</summary>
    public ScriptedAnalyzer Analyzer { get; } = new();

    public BlobServiceClient Blobs => new(_azurite.GetConnectionString());

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public string AnvilRpcUrl => $"http://{_anvil.Hostname}:{_anvil.GetMappedPublicPort(8545)}";

    public async ValueTask InitializeAsync() =>
        await Task.WhenAll(_postgres.StartAsync(), _azurite.StartAsync(), _anvil.StartAsync());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development => the API applies EF Core migrations at startup, like it does under Aspire.
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:evidencedb", _postgres.GetConnectionString());
        builder.UseSetting("ConnectionStrings:blobs", _azurite.GetConnectionString());
        builder.UseSetting("Evidence:Upload:MaxFileSizeBytes", (50 * 1024 * 1024).ToString());
        // Aspire resolves the "keycloak" service through configuration; here it points at the test container.
        builder.UseSetting("services:keycloak:http:0", keycloak.BaseUrl);
        builder.UseSetting("Blockchain:RpcUrl", AnvilRpcUrl);
        builder.UseSetting("Blockchain:PrivateKey", AnvilPrivateKey);
        builder.UseSetting("Blockchain:DeployIfMissing", "true");
        builder.UseSetting("Blockchain:RetryDelay", "00:00:00.010");

        // The API does not anchor; the tests drive the worker's service in-process so they control the timing.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEvidenceAnalyzer>();
            services.AddSingleton<IEvidenceAnalyzer>(Analyzer);
        });
        builder.ConfigureServices(services => services.AddAnchoringServices(new AnchoringOptions
        {
            MaxBatchEvents = 100,
            MaxBatchAge = TimeSpan.Zero, // cut a batch as soon as there is any event
            RequiredConfirmations = 1,
            TransactionLostAfter = TimeSpan.FromSeconds(1),
        }));
    }

    /// <summary>A client that sends a real Keycloak token for the given demo user (see <see cref="TestUsers"/>).</summary>
    public HttpClient As(string username) => CreateDefaultClient(new BearerTokenHandler(keycloak, username));

    /// <summary>A client without credentials.</summary>
    public HttpClient Anonymous() => CreateClient();

    /// <summary>Deploys the contract (if needed) and runs the anchoring service until it has nothing left to do.</summary>
    public async Task<AnchoringRun> AnchorAllAsync(CancellationToken ct)
    {
        await Services.GetRequiredService<IAnchorRegistry>().EnsureContractAsync(ct);

        int created = 0, submitted = 0, confirmed = 0, failures = 0;
        for (var pass = 0; pass < 20; pass++)
        {
            await using var scope = Services.CreateAsyncScope();
            var run = await scope.ServiceProvider.GetRequiredService<AnchoringService>().RunOnceAsync(ct);
            created += run.BatchesCreated;
            submitted += run.BatchesSubmitted;
            confirmed += run.BatchesConfirmed;
            failures += run.Failures;
            if (!run.DidWork)
            {
                break;
            }
        }

        return new AnchoringRun(created, submitted, confirmed, failures);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        await _azurite.DisposeAsync();
        await _anvil.DisposeAsync();
    }
}
