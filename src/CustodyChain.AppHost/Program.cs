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
#pragma warning disable ASPIRECERTIFICATES001 // experimental in Aspire 17; the only way to get plain HTTP
var keycloak = builder.AddKeycloak("keycloak", port: 8080)
    .WithRealmImport("../../keycloak")
    // Aspire 17 serves Keycloak over HTTPS with a development certificate by default. The SPA, the token issuer and
    // the API authority all use plain http://localhost:8080 in development, so the certificate is switched off.
    .WithoutHttpsCertificate();
#pragma warning restore ASPIRECERTIFICATES001

// Local language model. The Analysis API asks it to classify evidence and to find names and addresses; everything
// with a checksum (DNI/NIE, IBAN) is decided by deterministic validators, not by the model. The first start downloads
// the image and the model (a few GB), so resources that wait for it stay in "Waiting" for a while: that is normal.
// A GPU is optional: add .WithGPUSupport() if the NVIDIA container toolkit is installed.
var ollama = builder.AddOllama("ollama").WithDataVolume();
var chat = ollama.AddModel("chat", "qwen3:4b-instruct");

// Internal service: no external endpoint. Only the Evidence API calls it, and it only ever receives extracted text.
// AddDotnetProject has no launch profile, so each service must declare its endpoint: Aspire then picks a free port
// and hands it to Kestrel through ASPNETCORE_HTTP_PORTS (otherwise every service binds 5000 and they collide).
var analysisApi = builder.AddDotnetProject("analysis-api", "../Analysis.Api")
    .WithHttpEndpoint(env: "ASPNETCORE_HTTP_PORTS")
    .WithReference(chat)
    .WaitFor(chat);

// Which chain anchors the custody log. By default a local Anvil node (state kept in a volume so deployed contracts and
// anchored roots survive restarts together with the PostgreSQL volume). Defining the parameter
// Parameters:blockchain-rpc-url (plus the secret blockchain-private-key) switches to a public network such as
// Arbitrum Sepolia and no Anvil container is started. See docs/testnet.md.
var publicChain = !string.IsNullOrWhiteSpace(builder.Configuration["Parameters:blockchain-rpc-url"]);

IResourceBuilder<ContainerResource>? anvil = null;
IResourceBuilder<ParameterResource>? chainRpc = null;
IResourceBuilder<ParameterResource>? chainKey = null;
EndpointReference? anvilRpc = null;
if (publicChain)
{
    // The RPC URL often embeds an API key, so it is a secret too. Neither value is ever written to the repo.
    chainRpc = builder.AddParameter("blockchain-rpc-url", secret: true);
    chainKey = builder.AddParameter("blockchain-private-key", secret: true);
}
else
{
    anvil = builder.AddContainer("anvil", "ghcr.io/foundry-rs/foundry", "latest")
        .WithEntrypoint("anvil")
        .WithArgs("--host", "0.0.0.0", "--state", "/anvil-data/state.json", "--state-interval", "10")
        .WithVolume("custodychain-anvil-data", "/anvil-data")
        .WithHttpEndpoint(targetPort: 8545, name: "rpc");
    anvilRpc = anvil.GetEndpoint("rpc");
}

// Optional: an already deployed EvidenceAnchor (e.g. the one in the README). Without it the worker deploys its own.
var contractAddress = builder.Configuration["Parameters:blockchain-contract-address"];

var evidenceApi = builder.AddDotnetProject("evidence-api", "../Evidence.Api")
    .WithHttpEndpoint(env: "ASPNETCORE_HTTP_PORTS")
    .WithReference(evidenceDb)
    .WithReference(blobs)
    .WithReference(keycloak)
    .WithReference(analysisApi)
    .WaitFor(evidenceDb)
    .WaitFor(blobs)
    .WaitFor(keycloak)
    .WithExternalHttpEndpoints();

// Deploys the contract on first start (DeployIfMissing), then batches custody events and anchors their Merkle root.
var anchoringWorker = builder.AddDotnetProject("anchoring-worker", "../Anchoring.Worker")
    .WithReference(evidenceDb)
    .WaitFor(evidenceDb)
    .WaitFor(evidenceApi); // the API applies the migrations in Development

if (publicChain)
{
    evidenceApi.WithEnvironment("Blockchain__RpcUrl", chainRpc!);
    anchoringWorker
        .WithEnvironment("Blockchain__RpcUrl", chainRpc!)
        .WithEnvironment("Blockchain__PrivateKey", chainKey!)
        // Spending test ether on a deployment is only done when no address was given.
        .WithEnvironment("Blockchain__DeployIfMissing", string.IsNullOrWhiteSpace(contractAddress) ? "true" : "false");
}
else
{
    evidenceApi.WithEnvironment("Blockchain__RpcUrl", anvilRpc!);
    anchoringWorker
        .WithEnvironment("Blockchain__RpcUrl", anvilRpc!)
        .WithEnvironment("Blockchain__PrivateKey", AnvilDevPrivateKey)
        .WithEnvironment("Blockchain__DeployIfMissing", "true")
        .WaitFor(anvil!);
}

if (!string.IsNullOrWhiteSpace(contractAddress))
{
    evidenceApi.WithEnvironment("Blockchain__ContractAddress", contractAddress);
    anchoringWorker.WithEnvironment("Blockchain__ContractAddress", contractAddress);
}

if (builder.Environment.IsDevelopment())
{
    // Projects added with AddDotnetProject do not inherit a launch profile: without this the services would skip
    // the Development-only startup migration, Scalar and the health endpoints.
    evidenceApi.WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development");
    analysisApi.WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development");
    anchoringWorker.WithEnvironment("DOTNET_ENVIRONMENT", "Development");
}

// Angular front-end. `ng serve` proxies /api to the Evidence API (web/proxy.conf.js reads the address Aspire injects
// through the reference below), so the browser talks to a single origin and no CORS is needed. The port is fixed
// because the Keycloak client only accepts http://localhost:4200 as redirect URI (keycloak/realm-export.json).
builder.AddJavaScriptApp("web", "../../web", "start")
    .WithHttpEndpoint(port: 4200, targetPort: 4200, isProxied: false)
    .WithReference(evidenceApi)
    .WaitFor(evidenceApi)
    .WaitFor(keycloak)
    .WithExternalHttpEndpoints();

builder.Build().Run();
