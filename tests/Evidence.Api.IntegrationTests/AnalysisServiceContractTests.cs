extern alias AnalysisApi;

using System.Text.Json;
using Analysis.Contracts;
using Evidence.Application;
using Evidence.Infrastructure.Analysis;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Evidence.Api.IntegrationTests;

/// <summary>
/// The seam between the two services: the Evidence API's real HTTP adapter against the real Analysis API (agent,
/// validators, guardrails), with only the language model scripted. It proves both sides still agree on the JSON.
/// </summary>
public sealed class AnalysisServiceContractTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private sealed class ScriptedChat(Func<string> answer) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, answer())));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    private sealed class AnalysisApiFactory(Func<string> modelAnswer) : WebApplicationFactory<AnalysisApi::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:chat", "Endpoint=http://127.0.0.1:1;Model=scripted");
            builder.UseSetting("Analysis:MaxTextChars", "500");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(new ScriptedChat(modelAnswer));
            });
        }
    }

    private readonly List<IDisposable> _disposables = [];

    private IEvidenceAnalyzer ClientFor(Func<string> modelAnswer)
    {
        var factory = new AnalysisApiFactory(modelAnswer);
        var http = factory.CreateClient();
        _disposables.Add(http);
        _disposables.Add(factory);
        return new AnalysisServiceClient(http);
    }

    public void Dispose()
    {
        foreach (var d in _disposables)
        {
            d.Dispose();
        }
    }

    [Fact]
    public async Task The_adapter_and_the_service_agree_on_the_wire_format()
    {
        const string text = "Informe. Titular Marta Vidal, DNI 12345678Z, IBAN ES91 2100 0418 4502 0005 1332.";
        var client = ClientFor(() => JsonSerializer.Serialize(new
        {
            category = "report",
            summary = "Un informe.",
            confidence = 0.9,
            findings = new[] { new { type = "Name", text = "Marta Vidal", confidence = 0.8 } },
        }, WebJson));

        var analysis = await client.AnalyzeAsync(new AnalysisRequest("informe.txt", "text/plain", text), Ct);

        Assert.True(analysis.ModelUsed);
        Assert.Equal("Report", analysis.Category);
        Assert.Equal(
            [(PiiType.Name, PiiSource.Model, "Marta Vidal"), (PiiType.DniNie, PiiSource.Rule, "12345678Z"), (PiiType.Iban, PiiSource.Rule, "ES91 2100 0418 4502 0005 1332")],
            analysis.PiiFindings.Select(f => (f.Type, f.Source, text.Substring(f.Start, f.Length))));
    }

    [Fact]
    public async Task A_failing_model_still_returns_the_validators_findings_over_http()
    {
        var client = ClientFor(() => throw new InvalidOperationException("model crashed"));

        var analysis = await client.AnalyzeAsync(new AnalysisRequest("a.txt", "text/plain", "DNI 12345678Z"), Ct);

        Assert.False(analysis.ModelUsed);
        Assert.Null(analysis.Category);
        Assert.Equal(PiiType.DniNie, Assert.Single(analysis.PiiFindings).Type);
    }

    [Fact]
    public async Task A_refused_request_becomes_an_unavailable_error_for_the_caller()
    {
        var client = ClientFor(() => "{}");

        await Assert.ThrowsAsync<AnalysisUnavailableException>(() =>
            client.AnalyzeAsync(new AnalysisRequest("a.txt", "text/plain", new string('x', 501)), Ct));
    }

    [Fact]
    public async Task An_unreachable_service_becomes_an_unavailable_error()
    {
        using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:1") };

        await Assert.ThrowsAsync<AnalysisUnavailableException>(() =>
            new AnalysisServiceClient(http).AnalyzeAsync(new AnalysisRequest("a.txt", "text/plain", "x"), Ct));
    }
}
