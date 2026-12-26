using Analysis.Api.Agent;
using Analysis.Api.Detection;
using Analysis.Contracts;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// The model is an Aspire resource named "chat" (Ollama, qwen3:4b-instruct); the connection string carries endpoint and model.
builder.AddOllamaApiClient("chat").AddChatClient();

builder.Services.Configure<AnalysisOptions>(builder.Configuration.GetSection(AnalysisOptions.SectionName));

// The shared defaults (10 s per attempt, 3 retries, 100 s HttpClient timeout) are made for quick REST calls and cancel a
// model that is simply thinking. The Ollama client uses the unnamed HTTP client, whose pipeline is called "-standard".
// No retries: repeating a request would only start the same expensive generation again.
builder.Services.ConfigureHttpClientDefaults(http => http.ConfigureHttpClient(client => client.Timeout = Timeout.InfiniteTimeSpan));
builder.Services.AddOptions<HttpStandardResilienceOptions>("-standard")
    .Configure<IOptions<AnalysisOptions>>((resilience, analysis) =>
    {
        var timeout = analysis.Value.ModelTimeout;
        resilience.Retry.DisableForUnsafeHttpMethods(); // POST: never replayed (the option itself cannot be 0)
        resilience.AttemptTimeout.Timeout = timeout;
        resilience.TotalRequestTimeout.Timeout = timeout + TimeSpan.FromSeconds(5);
        resilience.CircuitBreaker.SamplingDuration = timeout * 2 + TimeSpan.FromSeconds(10);
    });
builder.Services.AddSingleton<PiiDetector>();
builder.Services.AddSingleton<EvidenceAnalysisAgent>();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapDefaultEndpoints();

// Internal service: the Evidence API is its only caller and it is not exposed outside the AppHost network.
// It receives text only (never the file), keeps no state, and knows nothing about case files or users.
app.MapPost("/api/analyze", async (
        AnalysisRequest request, EvidenceAnalysisAgent agent, IOptions<AnalysisOptions> options, CancellationToken ct) =>
    {
        if (request.Text is null || request.Text.Length > options.Value.MaxTextChars)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.Text)] = [$"Text is required and must be at most {options.Value.MaxTextChars} characters."],
            });
        }

        return Results.Ok(await agent.AnalyzeAsync(request, ct));
    })
    .WithName("Analyze")
    .Produces<EvidenceAnalysis>();

await app.RunAsync();

public partial class Program;
