using Analysis.Contracts;
using Evidence.Application;

namespace Evidence.Api.IntegrationTests;

/// <summary>
/// Stands in for the Analysis API in the Evidence API's tests: deterministic, instant and scriptable. The real
/// service (agent, validators, guardrails) has its own tests; here only what the Evidence API does with an analysis
/// matters. <see cref="Handler"/> can be replaced per test (each test class has its own factory, and its tests run
/// one after the other).
/// </summary>
public sealed class ScriptedAnalyzer : IEvidenceAnalyzer
{
    public const string SecretName = "Marta Vidal";
    public const string SecretId = "12345678Z";
    public const string SecretMail = "marta@example.org";

    private readonly Lock _gate = new();
    private readonly List<AnalysisRequest> _requests = [];

    public Func<AnalysisRequest, EvidenceAnalysis> Handler { get; set; } = Default;

    public IReadOnlyList<AnalysisRequest> Requests
    {
        get { lock (_gate) { return [.. _requests]; } }
    }

    public Task<EvidenceAnalysis> AnalyzeAsync(AnalysisRequest request, CancellationToken ct)
    {
        lock (_gate)
        {
            _requests.Add(request);
        }

        return Task.FromResult(Handler(request));
    }

    public void Reset() => Handler = Default;

    /// <summary>A report; names, the demo DNI and the demo e-mail are personal data wherever they appear.</summary>
    public static EvidenceAnalysis Default(AnalysisRequest request) => new(
        "Report", "Un informe de prueba.", 0.9, ModelUsed: true,
        [
            .. Find(request.Text, SecretName, PiiType.Name, PiiSource.Model),
            .. Find(request.Text, SecretId, PiiType.DniNie, PiiSource.Rule),
            .. Find(request.Text, SecretMail, PiiType.Email, PiiSource.Rule),
        ]);

    public static IEnumerable<PiiFinding> Find(string text, string needle, PiiType type, PiiSource source)
    {
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            yield return new PiiFinding(type, index, needle.Length, 0.9, source);
            index += needle.Length;
        }
    }
}
