using Microsoft.Extensions.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

// Anvil's first well-known development account. The key is public (it is in every Foundry tutorial) and only
// ever holds worthless test ether; real networks get their key from user secrets / the environment, never from here.
const string AnvilDevPrivateKey = "0xac0974bec39a17e36ba4a6b4d238ff944bacb478cbed5efcae784d7bf4f2ff80";

var postgres = builder.AddPostgres("postgres").WithDataVolume();
var evidenceDb = postgres.AddDatabase("evidencedb");

var storage = builder.AddAzureStorage("storage").RunAsEmulator(azurite => azurite.WithDataVolume());
var blobs = storage.AddBlobs("blobs");

// Identity provider. The realm (roles, demo users, clients) is imported from keycloak/realm-export.json. There is
// deliberately no data volume: the realm is re-imported on every start, so the demo users are always the committed
// ones. The port is fixed because the token issuer (iss) must be the same URL the API uses to fetch the signing keys.
var keycloak = builder.AddKeycloak("keycloak", port: 8080)
    .WithRealmImport("../../keycloak");

// Local EVM node. State is kept in a volume so deployed contracts and anchored roots survive restarts together
// with the PostgreSQL volume (otherwise the database would point at a chain that no longer has them).
var anvil = builder.AddContainer("anvil", "ghcr.io/foundry-rs/foundry", "latest")
    .WithEntrypoint("anvil")
    .WithArgs("--host", "0.0.0.0", "--state", "/anvil-data/state.json", "--state-interval", "10")
    .WithVolume("custodychain-anvil-data", "/anvil-data")
    .WithHttpEndpoint(targetPort: 8545, name: "rpc");
var anvilRpc = anvil.GetEndpoint("rpc");

var evidenceApi = builder.AddDotnetProject("evidence-api", "../Evidence.Api")
    .WithReference(evidenceDb)
    .WithReference(blobs)
    .WithReference(keycloak)
    .WithEnvironment("Blockchain__RpcUrl", anvilRpc)
    .WaitFor(evidenceDb)
    .WaitFor(blobs)
    .WaitFor(keycloak)
    .WithExternalHttpEndpoints();

// Deploys the contract on first start (DeployIfMissing), then batches custody events and anchors their Merkle root.
var anchoringWorker = builder.AddDotnetProject("anchoring-worker", "../Anchoring.Worker")
    .WithReference(evidenceDb)
    .WithEnvironment("Blockchain__RpcUrl", anvilRpc)
    .WithEnvironment("Blockchain__PrivateKey", AnvilDevPrivateKey)
    .WithEnvironment("Blockchain__DeployIfMissing", "true")
    .WaitFor(evidenceDb)
    .WaitFor(evidenceApi) // the API applies the migrations in Development
    .WaitFor(anvil);

if (builder.Environment.IsDevelopment())
{
    // Projects added with AddDotnetProject do not inherit a launch profile: without this the services would skip
    // the Development-only startup migration, Scalar and the health endpoints.
    evidenceApi.WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development");
    anchoringWorker.WithEnvironment("DOTNET_ENVIRONMENT", "Development");
}

builder.Build().Run();
