using Microsoft.Extensions.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres").WithDataVolume();
var evidenceDb = postgres.AddDatabase("evidencedb");

var storage = builder.AddAzureStorage("storage").RunAsEmulator(azurite => azurite.WithDataVolume());
var blobs = storage.AddBlobs("blobs");

var evidenceApi = builder.AddDotnetProject("evidence-api", "../Evidence.Api")
    .WithReference(evidenceDb)
    .WithReference(blobs)
    .WaitFor(evidenceDb)
    .WaitFor(blobs)
    .WithExternalHttpEndpoints();

if (builder.Environment.IsDevelopment())
{
    // Projects added with AddDotnetProject do not inherit a launch profile: without this the API
    // would skip the Development-only startup migration, Scalar and the health endpoints.
    evidenceApi.WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development");
}

builder.Build().Run();
