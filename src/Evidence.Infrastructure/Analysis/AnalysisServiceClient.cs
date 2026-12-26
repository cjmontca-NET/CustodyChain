using System.Net.Http.Json;
using Analysis.Contracts;
using Evidence.Application;

namespace Evidence.Infrastructure.Analysis;

public sealed class AnalysisOptions
{
    public const string SectionName = "Analysis";

    /// <summary>
    /// How long to wait for the analysis service. A small model on a CPU can take minutes; the default resilience
    /// handler's 30 seconds would cancel a perfectly healthy request.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(5);
}

/// <summary>HTTP adapter for the Analysis API. Sends text only; the file never leaves the Evidence API.</summary>
public sealed class AnalysisServiceClient(HttpClient http) : IEvidenceAnalyzer
{
    public async Task<EvidenceAnalysis> AnalyzeAsync(AnalysisRequest request, CancellationToken ct)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("/api/analyze", request, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new AnalysisUnavailableException(
                    $"The analysis service answered {(int)response.StatusCode} {response.ReasonPhrase}.");
            }

            return await response.Content.ReadFromJsonAsync<EvidenceAnalysis>(ct)
                ?? throw new AnalysisUnavailableException("The analysis service returned an empty answer.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new AnalysisUnavailableException("The analysis service could not be reached or took too long.", ex);
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new AnalysisUnavailableException("The analysis service returned an unreadable answer.", ex);
        }
    }
}
