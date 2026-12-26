using System.Security.Claims;
using Evidence.Api.Infrastructure;
using Evidence.Api.Security;
using Evidence.Application;
using Evidence.Domain;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Evidence.Api.Endpoints;

public static class EvidenceEndpoints
{
    public const string ClientHashHeader = "X-Content-Sha256";

    public static IEndpointRouteBuilder MapEvidenceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/case-files/{id:guid}/evidence", UploadAsync)
            .WithTags("Evidence")
            .RequireAuthorization(Policies.Register)
            .WithName("UploadEvidence")
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<EvidenceItemResponse>(StatusCodes.Status201Created);

        var evidence = app.MapGroup("/api/evidence").WithTags("Evidence");

        evidence.MapGet("/{id:guid}", async (Guid id, EvidenceUseCases useCases, CancellationToken ct) =>
            Results.Ok(EvidenceItemResponse.From(await useCases.GetAsync(id, ct))))
            .RequireAuthorization(Policies.ReadMetadata)
            .WithName("GetEvidence")
            .Produces<EvidenceItemResponse>();

        evidence.MapGet("/{id:guid}/content", GetContentAsync)
            .RequireAuthorization(Policies.ReadContent)
            .WithName("GetEvidenceContent")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status206PartialContent);

        evidence.MapPost("/{id:guid}/transfer", async (
                Guid id, TransferRequest request, ClaimsPrincipal user, EvidenceUseCases useCases, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(request.NewCustodian) || request.NewCustodian.Length > 200)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                    {
                        [nameof(request.NewCustodian)] = ["New custodian is required (max 200 characters)."],
                    });
                }

                var item = await useCases.TransferAsync(id, request.NewCustodian, user.GetActor(), ct);
                return Results.Ok(EvidenceItemResponse.From(item));
            })
            .RequireAuthorization(Policies.ChangeCustody)
            .WithName("TransferEvidence")
            .Produces<EvidenceItemResponse>();

        evidence.MapGet("/{id:guid}/custody", async (Guid id, EvidenceUseCases useCases, CancellationToken ct) =>
            Results.Ok((await useCases.GetCustodyAsync(id, ct)).Select(CustodyEventResponse.From)))
            .RequireAuthorization(Policies.ReadMetadata)
            .WithName("GetCustodyLog")
            .Produces<IEnumerable<CustodyEventResponse>>();

        app.MapGet("/api/custody/verify", async (CustodyUseCases useCases, CancellationToken ct) =>
            Results.Ok(await useCases.VerifyChainAsync(ct)))
            .WithTags("Custody")
            .RequireAuthorization(Policies.ReadMetadata)
            .WithName("VerifyCustodyChain")
            .Produces<ChainVerification>();

        return app;
    }

    /// <summary>
    /// Streams the blob with HTTP Range support (video seeking). The SHA-256 is the strong ETag.
    /// Only the first request of a transfer is logged: follow-up ranges, and conditional requests that
    /// may be answered with 304, do not create custody events.
    /// </summary>
    private static async Task<IResult> GetContentAsync(
        Guid id, bool? preview, HttpRequest request, ClaimsPrincipal user, EvidenceUseCases useCases, CancellationToken ct)
    {
        var isPreview = preview == true;
        var range = request.GetTypedHeaders().Range;
        var startsAtBeginning = range is null || range.Ranges.FirstOrDefault()?.From == 0;
        var conditional = request.Headers.ContainsKey(HeaderNames.IfNoneMatch)
                          || request.Headers.ContainsKey(HeaderNames.IfModifiedSince);

        var content = await useCases.OpenContentAsync(
            id,
            user.GetActor(),
            isPreview ? CustodyAction.Viewed : CustodyAction.Downloaded,
            recordAccess: startsAtBeginning && !conditional,
            ct);

        return Results.Stream(
            content.Stream,
            content.Item.ContentType,
            fileDownloadName: isPreview ? null : content.Item.OriginalFileName,
            lastModified: content.Item.UploadedAt,
            entityTag: new EntityTagHeaderValue($"\"{content.Item.Sha256.Value}\""),
            enableRangeProcessing: true);
    }

    /// <summary>
    /// Streams the first file part of a multipart body straight into storage. The body is never
    /// buffered in memory or on disk by ASP.NET Core (no IFormFile), so 500 MB uploads are cheap.
    /// </summary>
    private static async Task<IResult> UploadAsync(
        Guid id,
        HttpRequest request,
        ClaimsPrincipal user,
        UploadEvidenceUseCase useCase,
        IOptions<UploadOptions> options,
        CancellationToken ct)
    {
        // Kestrel enforces the limit; in-memory test servers do not expose the feature.
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = options.Value.MaxFileSizeBytes;
        }

        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
            || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || HeaderUtilities.RemoveQuotes(mediaType.Boundary).Length == 0)
        {
            throw new InvalidUploadException("Request must be multipart/form-data with a boundary.");
        }

        var reader = new MultipartReader(HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value!, request.Body);

        MultipartSection? section;
        while ((section = await reader.ReadNextSectionAsync(ct)) is not null)
        {
            if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                || !disposition.IsFileDisposition())
            {
                continue; // ignore non-file form fields
            }

            var fileName = Path.GetFileName(
                HeaderUtilities.RemoveQuotes(disposition.FileName).Value
                ?? disposition.FileNameStar.Value
                ?? "unnamed");

            var item = await useCase.ExecuteAsync(new UploadEvidenceCommand(
                id,
                fileName,
                section.ContentType ?? "application/octet-stream",
                section.Body,
                user.GetActor(),
                request.Headers[ClientHashHeader].FirstOrDefault()), ct);

            return Results.Created($"/api/evidence/{item.Id}", EvidenceItemResponse.From(item));
        }

        throw new InvalidUploadException("The multipart body contains no file part.");
    }
}
