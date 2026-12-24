using Evidence.Api.Infrastructure;
using Evidence.Application;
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
            .WithName("UploadEvidence")
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<EvidenceItemResponse>(StatusCodes.Status201Created);

        return app;
    }

    /// <summary>
    /// Streams the first file part of a multipart body straight into storage. The body is never
    /// buffered in memory or on disk by ASP.NET Core (no IFormFile), so 500 MB uploads are cheap.
    /// </summary>
    private static async Task<IResult> UploadAsync(
        Guid id,
        HttpRequest request,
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
                CaseFileEndpoints.AnonymousActor,
                request.Headers[ClientHashHeader].FirstOrDefault()), ct);

            return Results.Created($"/api/evidence/{item.Id}", EvidenceItemResponse.From(item));
        }

        throw new InvalidUploadException("The multipart body contains no file part.");
    }
}
