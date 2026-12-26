using Evidence.Application;
using Evidence.Infrastructure.Blockchain;
using Evidence.Infrastructure.Persistence;
using Evidence.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Nethereum.JsonRpc.Client;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;

namespace Evidence.Infrastructure;

public static class DependencyInjection
{
    public const string DatabaseResource = "evidencedb";
    public const string BlobsResource = "blobs";

    /// <summary>
    /// Registers EF Core (PostgreSQL), the blockchain adapter and the anchor-batch outbox: everything the anchoring
    /// worker needs. <see cref="AddEvidenceInfrastructure"/> builds on it.
    /// </summary>
    public static IHostApplicationBuilder AddEvidenceDatabase(this IHostApplicationBuilder builder)
    {
        // No automatic retries: appending to the custody chain runs in a user transaction (advisory lock +
        // chaining), which EF's retrying execution strategy does not allow, and replaying an already
        // chained event is not safe. Transient failures surface as errors and the client retries.
        builder.AddNpgsqlDbContext<EvidenceDbContext>(DatabaseResource, settings => settings.DisableRetry = true);

        builder.Services.AddSingleton(TimeProvider.System);
        builder.AddBlockchain();
        builder.Services.AddScoped<IAnchorBatches, AnchorBatchRepository>();
        return builder;
    }

    /// <summary>Registers EF Core (PostgreSQL), Azure Blob storage, the blockchain adapter and the application use cases.</summary>
    public static IHostApplicationBuilder AddEvidenceInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.AddEvidenceDatabase();
        builder.AddAzureBlobServiceClient(BlobsResource);

        builder.Services.AddScoped<ICaseFileRepository, CaseFileRepository>();
        builder.Services.AddSingleton<IEvidenceStorage, AzureBlobEvidenceStorage>();
        builder.Services.AddScoped<ICustodyLog, CustodyLog>();
        builder.Services.AddScoped<CaseFileUseCases>();
        builder.Services.AddScoped<EvidenceUseCases>();
        builder.Services.AddScoped<CustodyUseCases>();
        builder.Services.AddScoped<UploadEvidenceUseCase>();
        builder.Services.AddScoped<VerificationUseCases>();
        return builder;
    }

    /// <summary>
    /// The <c>IAnchorRegistry</c> adapter (JSON-RPC via Nethereum). Safe to register without a node: it only connects
    /// when something is anchored or verified against the chain.
    /// </summary>
    private static void AddBlockchain(this IHostApplicationBuilder builder)
    {
        builder.Services.Configure<BlockchainOptions>(builder.Configuration.GetSection(BlockchainOptions.SectionName));

        // Exponential backoff with jitter for read calls (never for the anchor transaction itself).
        builder.Services.AddResiliencePipeline(NethereumAnchorRegistry.ResiliencePipelineName, (pipeline, context) => pipeline.AddRetry(
            new RetryStrategyOptions
            {
                MaxRetryAttempts = 4,
                Delay = context.ServiceProvider.GetRequiredService<IOptions<BlockchainOptions>>().Value.RetryDelay,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = new PredicateBuilder()
                    .Handle<HttpRequestException>()
                    .Handle<RpcClientUnknownException>()
                    .Handle<RpcClientTimeoutException>(),
            }));
        builder.Services.AddSingleton<NethereumAnchorRegistry>();
        builder.Services.AddSingleton<IAnchorRegistry>(sp => sp.GetRequiredService<NethereumAnchorRegistry>());
    }

    /// <summary>Services of the anchoring worker: batching, submission and confirmation of Merkle roots.</summary>
    public static IHostApplicationBuilder AddAnchoring(this IHostApplicationBuilder builder)
    {
        builder.Services.AddAnchoringServices(
            builder.Configuration.GetSection("Anchoring").Get<AnchoringOptions>() ?? new AnchoringOptions());
        return builder;
    }

    /// <summary>Same as <see cref="AddAnchoring"/> with explicit options (used by tests).</summary>
    public static IServiceCollection AddAnchoringServices(this IServiceCollection services, AnchoringOptions options)
    {
        services.AddSingleton(options);
        services.AddSingleton<AnchoringMetrics>();
        services.AddScoped<AnchoringService>();
        return services;
    }
}
