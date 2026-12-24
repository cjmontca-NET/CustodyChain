using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.Azurite;
using Testcontainers.PostgreSql;

namespace Evidence.Api.IntegrationTests;

/// <summary>Boots the real API against throw-away PostgreSQL and Azurite containers.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly AzuriteContainer _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:latest")
        .WithCommand("--skipApiVersionCheck")
        .Build();

    public BlobServiceClient Blobs => new(_azurite.GetConnectionString());

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public async ValueTask InitializeAsync() =>
        await Task.WhenAll(_postgres.StartAsync(), _azurite.StartAsync());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development => the API applies EF Core migrations at startup, like it does under Aspire.
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:evidencedb", _postgres.GetConnectionString());
        builder.UseSetting("ConnectionStrings:blobs", _azurite.GetConnectionString());
        builder.UseSetting("Evidence:Upload:MaxFileSizeBytes", (50 * 1024 * 1024).ToString());
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        await _azurite.DisposeAsync();
    }
}
