using Evidence.Api.Infrastructure;
using Evidence.Api.Security;
using Evidence.Application;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Evidence.Api.Endpoints;

/// <summary>
/// Public verification: anyone can check an item or a file without trusting the operator. The report carries the
/// Merkle proofs, so a third party can repeat the last step directly against the contract (<c>verify</c>).
/// Checking a registered item is anonymous by default and can be restricted to signed-in users with
/// <c>Verification:AllowAnonymous=false</c>; checking a file is always anonymous.
/// </summary>
public static class VerifyEndpoints
{
    public static IEndpointRouteBuilder MapVerifyEndpoints(this IEndpointRouteBuilder app)
    {
        var verify = app.MapGroup("/api/verify").WithTags("Verification");
        var allowAnonymous = app.ServiceProvider.GetRequiredService<IConfiguration>()
            .GetValue(AuthenticationExtensions.AllowAnonymousVerificationKey, true);

        var evidence = verify.MapGet("/evidence/{id:guid}", async (Guid id, VerificationUseCases useCases, CancellationToken ct) =>
                Results.Ok(await useCases.VerifyEvidenceAsync(id, ct)))
            .WithName("VerifyEvidence")
            .Produces<VerificationReport>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        _ = allowAnonymous ? evidence.AllowAnonymous() : evidence.RequireAuthorization(Policies.Verify);

        verify.MapPost("/file", VerifyFileAsync)
            .AllowAnonymous()
            .WithName("VerifyFile")
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<FileVerificationReport>()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    private static async Task<IResult> VerifyFileAsync(
        HttpRequest request, VerificationUseCases useCases, IOptions<UploadOptions> options, CancellationToken ct)
    {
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
            if (ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                && disposition.IsFileDisposition())
            {
                // The file is only hashed while it streams in: it is never stored.
                return Results.Ok(await useCases.VerifyFileAsync(section.Body, ct));
            }
        }

        throw new InvalidUploadException("The request contains no file part.");
    }
}
