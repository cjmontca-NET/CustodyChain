using System.Security.Claims;
using Evidence.Api.Security;
using Evidence.Application;

namespace Evidence.Api.Endpoints;

public static class CaseFileEndpoints
{
    public static IEndpointRouteBuilder MapCaseFileEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/case-files").WithTags("Case files");

        group.MapPost("/", async (CreateCaseFileRequest request, ClaimsPrincipal user, CaseFileUseCases useCases, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 300)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    [nameof(request.Title)] = ["Title is required and must be at most 300 characters."],
                });
            }

            var caseFile = await useCases.CreateAsync(request.Title, user.GetActor(), ct);
            return Results.Created($"/api/case-files/{caseFile.Id}", CaseFileResponse.From(caseFile));
        })
        .RequireAuthorization(Policies.Register)
        .WithName("CreateCaseFile")
        .Produces<CaseFileResponse>(StatusCodes.Status201Created);

        group.MapGet("/", async (int? limit, CaseFileUseCases useCases, CancellationToken ct) =>
            Results.Ok((await useCases.ListAsync(limit ?? 100, ct)).Select(CaseFileSummaryResponse.From)))
        .RequireAuthorization(Policies.ReadMetadata)
        .WithName("ListCaseFiles")
        .Produces<IEnumerable<CaseFileSummaryResponse>>();

        group.MapGet("/{id:guid}", async (Guid id, CaseFileUseCases useCases, CancellationToken ct) =>
            Results.Ok(CaseFileResponse.From(await useCases.GetAsync(id, ct))))
        .RequireAuthorization(Policies.ReadMetadata)
        .WithName("GetCaseFile")
        .Produces<CaseFileResponse>();

        group.MapPost("/{id:guid}/seal", async (Guid id, ClaimsPrincipal user, CaseFileUseCases useCases, CancellationToken ct) =>
            Results.Ok(CaseFileResponse.From(await useCases.SealAsync(id, user.GetActor(), ct))))
        .RequireAuthorization(Policies.ChangeCustody)
        .WithName("SealCaseFile")
        .Produces<CaseFileResponse>();

        return app;
    }
}
