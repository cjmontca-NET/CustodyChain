using Evidence.Application;
using Evidence.Infrastructure.Persistence;
using Evidence.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Evidence.Infrastructure;

public static class DependencyInjection
{
    public const string DatabaseResource = "evidencedb";
    public const string BlobsResource = "blobs";

    /// <summary>Registers EF Core (PostgreSQL), Azure Blob storage and the application use cases.</summary>
    public static IHostApplicationBuilder AddEvidenceInfrastructure(this IHostApplicationBuilder builder)
    {
        // No automatic retries: appending to the custody chain runs in a user transaction (advisory lock +
        // chaining), which EF's retrying execution strategy does not allow, and replaying an already
        // chained event is not safe. Transient failures surface as errors and the client retries.
        builder.AddNpgsqlDbContext<EvidenceDbContext>(DatabaseResource, settings => settings.DisableRetry = true);
        builder.AddAzureBlobServiceClient(BlobsResource);

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<ICaseFileRepository, CaseFileRepository>();
        builder.Services.AddSingleton<IEvidenceStorage, AzureBlobEvidenceStorage>();
        builder.Services.AddScoped<ICustodyLog, CustodyLog>();
        builder.Services.AddScoped<CaseFileUseCases>();
        builder.Services.AddScoped<EvidenceUseCases>();
        builder.Services.AddScoped<CustodyUseCases>();
        builder.Services.AddScoped<UploadEvidenceUseCase>();
        return builder;
    }
}
