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
        builder.AddNpgsqlDbContext<EvidenceDbContext>(DatabaseResource);
        builder.AddAzureBlobServiceClient(BlobsResource);

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<ICaseFileRepository, CaseFileRepository>();
        builder.Services.AddSingleton<IEvidenceStorage, AzureBlobEvidenceStorage>();
        builder.Services.AddScoped<CaseFileUseCases>();
        builder.Services.AddScoped<UploadEvidenceUseCase>();
        return builder;
    }
}
