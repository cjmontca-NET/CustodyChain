using Analysis.Contracts;

namespace Analysis.Api.Agent;

/// <summary>
/// Deterministic checks applied after the model. The model's answer is never used as is: the category must be in
/// the fixed list, numbers are clamped, and every finding is located in the real text (so an offset can never point
/// outside it) and merged with the rule-based findings, which always win.
/// </summary>
public static class AnalysisGuardrails
{
    public const int MaxSummaryLength = 400;
    public const int MaxFindingTextLength = 200;
    public const int MaxOccurrencesPerFinding = 50;

    public static EvidenceAnalysis Apply(ModelOutput? model, string text, IReadOnlyList<PiiFinding> ruleFindings)
    {
        if (model is null)
        {
            return Degraded(ruleFindings);
        }

        var findings = new List<PiiFinding>(ruleFindings);
        foreach (var candidate in LocateModelFindings(model.Findings, text))
        {
            // A rule finding is authoritative; model findings only fill the gaps and never overlap each other.
            if (!findings.Any(f => f.Overlaps(candidate)))
            {
                findings.Add(candidate);
            }
        }

        return new EvidenceAnalysis(
            EvidenceCategories.Normalize(model.Category),
            CleanSummary(model.Summary),
            Clamp(model.Confidence),
            ModelUsed: true,
            findings.OrderBy(f => f.Start).ThenByDescending(f => f.Length).ToList());
    }

    /// <summary>What is returned when the model failed: no category, but the validators' findings stay.</summary>
    public static EvidenceAnalysis Degraded(IReadOnlyList<PiiFinding> ruleFindings) =>
        new(Category: null, Summary: null, Confidence: 0, ModelUsed: false, ruleFindings.OrderBy(f => f.Start).ToList());

    /// <summary>
    /// Real models do not echo the requested labels: a 4B model answered "person" and "address" to a prompt that asked for
    /// "Name" and "Address". Only the two kinds the model may report are recognised, by their obvious synonyms.
    /// </summary>
    public static PiiType? ModelType(string? label)
    {
        var l = label?.Trim().ToLowerInvariant() ?? string.Empty;
        if (l.Contains("name", StringComparison.Ordinal) || l.Contains("person", StringComparison.Ordinal)
            || l.Contains("nombre", StringComparison.Ordinal) || l.Contains("persona", StringComparison.Ordinal))
        {
            return PiiType.Name;
        }

        if (l.Contains("address", StringComparison.Ordinal) || l.Contains("direcc", StringComparison.Ordinal)
            || l.Contains("domicilio", StringComparison.Ordinal) || l.Contains("street", StringComparison.Ordinal)
            || l.Contains("calle", StringComparison.Ordinal))
        {
            return PiiType.Address;
        }

        return null;
    }

    /// <summary>A model that reports 0 (or nothing) has not scored the finding: treat it as "unsure" rather than "impossible".</summary>
    private static double ModelConfidence(double value) => Clamp(value) is var c && c > 0 ? c : 0.5;

    public static double Clamp(double value) => double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);

    private static string? CleanSummary(string? summary)
    {
        var clean = string.Join(' ', (summary ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length == 0)
        {
            return null;
        }

        return clean.Length <= MaxSummaryLength ? clean : clean[..MaxSummaryLength].TrimEnd() + "…";
    }

    /// <summary>
    /// Models are unreliable at counting characters, so offsets are never taken from them: the quoted text is
    /// searched for in the document and every occurrence becomes a finding.
    /// </summary>
    private static IEnumerable<PiiFinding> LocateModelFindings(IReadOnlyList<ModelFinding>? findings, string text)
    {
        var accepted = new List<PiiFinding>();
        foreach (var finding in findings ?? [])
        {
            var type = ModelType(finding.Type); // everything a validator can decide is not the model's to report
            var quoted = finding.Text?.Trim();
            if (type is null || string.IsNullOrEmpty(quoted) || quoted.Length > MaxFindingTextLength)
            {
                continue;
            }

            var index = 0;
            for (var n = 0; n < MaxOccurrencesPerFinding; n++)
            {
                index = text.IndexOf(quoted, index, StringComparison.Ordinal);
                if (index < 0)
                {
                    break;
                }

                var located = new PiiFinding(type.Value, index, quoted.Length, ModelConfidence(finding.Confidence), PiiSource.Model);
                index += quoted.Length;

                // Two model findings on the same words (a name inside an address): keep the longer one.
                var clash = accepted.FindIndex(a => a.Overlaps(located));
                if (clash < 0)
                {
                    accepted.Add(located);
                }
                else if (located.Length > accepted[clash].Length)
                {
                    accepted[clash] = located;
                }
            }
        }

        return accepted;
    }
}
