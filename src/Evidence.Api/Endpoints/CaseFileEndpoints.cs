using Evidence.Application;

namespace Evidence.Api.Endpoints;

public static class CaseFileEndpoints
{
    // Phase 5 replaces this placeholder with the authenticated Keycloak user.
    internal const string AnonymousActor = "anonymous";

    public static IEndpointRouteBuilder MapCaseFileEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/case-files").WithTags("Case files");

        group.MapPost("/", async (CreateCaseFileRequest request, CaseFileUseCases useCases, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 300)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    [nameof(request.Title)] = ["Title is required and must be at most 300 characters."],
                });
            }

            var caseFile = await useCases.CreateAsync(request.Title, AnonymousActor, ct);
            return Results.Created($"/api/case-files/{caseFile.Id}", CaseFileResponse.From(caseFile));
        })
        .WithName("CreateCaseFile")
        .Produces<CaseFileResponse>(StatusCodes.Status201Created);

        group.MapGet("/{id:guid}", async (Guid id, CaseFileUseCases useCases, CancellationToken ct) =>
            Results.Ok(CaseFileResponse.From(await useCases.GetAsync(id, ct))))
        .WithName("GetCaseFile")
        .Produces<CaseFileResponse>();

        group.MapPost("/{id:guid}/seal", async (Guid id, CaseFileUseCases useCases, CancellationToken ct) =>
            Results.Ok(CaseFileResponse.From(await useCases.SealAsync(id, AnonymousActor, ct))))
        .WithName("SealCaseFile")
        .Produces<CaseFileResponse>();

        return app;
    }
}
