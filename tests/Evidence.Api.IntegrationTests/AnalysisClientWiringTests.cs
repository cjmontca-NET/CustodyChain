using System.Net;
using System.Net.Sockets;
using Analysis.Contracts;
using Evidence.Application;
using Evidence.Infrastructure;
using Evidence.Infrastructure.Analysis;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;

namespace Evidence.Api.IntegrationTests;

/// <summary>
/// The other tests replace the analyzer, so nothing else ever builds the real HTTP client. A bad resilience setting
/// (for instance zero retries, which the options validation rejects) would only show up on the first real analysis,
/// exactly as it did against a real model.
/// </summary>
public sealed class AnalysisClientWiringTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_client_is_built_with_a_timeout_that_fits_a_model()
    {
        var http = factory.Services.GetRequiredService<IHttpClientFactory>()
            .CreateClient(DependencyInjection.AnalysisClientName); // builds the handler chain and validates the options

        Assert.Equal("https+http://analysis-api/", http.BaseAddress!.ToString());

        // The attempt timeout is not readable from the built client; the behaviour test below covers retries and the
        // options are checked through the named pipeline of this client.
        var pipeline = factory.Services.GetRequiredService<IOptionsMonitor<HttpStandardResilienceOptions>>()
            .Get(DependencyInjection.AnalysisClientName + "-standard");
        Assert.Equal(TimeSpan.FromMinutes(5), pipeline.AttemptTimeout.Timeout);
        Assert.True(pipeline.TotalRequestTimeout.Timeout > pipeline.AttemptTimeout.Timeout);
        Assert.True(pipeline.CircuitBreaker.SamplingDuration >= pipeline.AttemptTimeout.Timeout * 2);
    }

    [Fact]
    public async Task A_failing_analysis_request_is_not_replayed_and_surfaces_as_unavailable()
    {
        var port = FreePort();
        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();
        var hits = 0;
        var serving = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await server.GetContextAsync();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                Interlocked.Increment(ref hits);
                context.Response.StatusCode = 503;
                context.Response.Close();
            }
        }, Ct);

        // "https+http://analysis-api" is resolved through configuration, like Aspire does with the AppHost reference.
        using var app = factory.WithWebHostBuilder(b => b.UseSetting("services:analysis-api:http:0", $"http://127.0.0.1:{port}"));
        var http = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(DependencyInjection.AnalysisClientName);

        await Assert.ThrowsAsync<AnalysisUnavailableException>(() =>
            new AnalysisServiceClient(http).AnalyzeAsync(new AnalysisRequest("a.txt", "text/plain", "x"), Ct));

        Assert.Equal(1, Volatile.Read(ref hits)); // the default pipeline would have tried four times
        server.Stop();
        await serving;
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
