using Evidence.Application;
using Evidence.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace Evidence.Api.Infrastructure;

/// <summary>Maps domain / application exceptions to RFC 9457 problem details.</summary>
internal sealed class DomainExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, title) = exception switch
        {
            CaseFileNotFoundException => (StatusCodes.Status404NotFound, "Case file not found"),
            EvidenceItemNotFoundException => (StatusCodes.Status404NotFound, "Evidence item not found"),
            ConcurrencyConflictException => (StatusCodes.Status409Conflict, "Concurrent modification"),
            InvalidCustodyTransferException => (StatusCodes.Status422UnprocessableEntity, "Invalid custody transfer"),
            DuplicateEvidenceException => (StatusCodes.Status409Conflict, "Duplicate evidence"),
            CaseFileSealedException => (StatusCodes.Status409Conflict, "Case file is sealed"),
            HashMismatchException => (StatusCodes.Status422UnprocessableEntity, "Hash mismatch"),
            BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } =>
                (StatusCodes.Status413PayloadTooLarge, "Upload too large"),
            ProposalNotFoundException => (StatusCodes.Status404NotFound, "Proposal not found"),
            ProposalNotPendingException => (StatusCodes.Status409Conflict, "Proposal already decided"),
            ProposalOutdatedException => (StatusCodes.Status409Conflict, "Proposal is outdated"),
            UnsupportedEvidenceTypeException => (StatusCodes.Status422UnprocessableEntity, "Content cannot be analysed"),
            AnalysisUnavailableException => (StatusCodes.Status503ServiceUnavailable, "Analysis service unavailable"),
            AnchorRegistryException => (StatusCodes.Status503ServiceUnavailable, "Blockchain unavailable"),
            InvalidUploadException => (StatusCodes.Status400BadRequest, "Invalid upload"),
            _ => (0, null),
        };

        if (status == 0)
        {
            return false;
        }

        context.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails = new ProblemDetails { Status = status, Title = title, Detail = exception.Message },
        });
    }
}

/// <summary>The multipart request is malformed (no file part, wrong content type...).</summary>
internal sealed class InvalidUploadException(string message) : Exception(message);
