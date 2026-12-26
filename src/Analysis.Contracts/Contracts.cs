using System.Text.Json.Serialization;

namespace Analysis.Contracts;

/// <summary>Kind of personal data a finding points at.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PiiType
{
    /// <summary>Spanish national (DNI) or foreigner (NIE) identity number, check letter validated.</summary>
    DniNie,
    Email,
    Phone,
    /// <summary>IBAN with a valid ISO 13616 mod-97 checksum.</summary>
    Iban,
    Address,
    Name,
}

/// <summary>Who produced a finding: a deterministic validator, or the language model.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PiiSource
{
    Rule,
    Model,
}

/// <summary>A span of the analysed text that holds personal data. Offsets are UTF-16 code units of <see cref="AnalysisRequest.Text"/>.</summary>
public sealed record PiiFinding(PiiType Type, int Start, int Length, double Confidence, PiiSource Source)
{
    [JsonIgnore]
    public int End => Start + Length;

    public bool Overlaps(PiiFinding other) => Start < other.End && other.Start < End;
}

/// <summary>Text extracted from an evidence item, plus the metadata that helps classify it.</summary>
public sealed record AnalysisRequest(string FileName, string ContentType, string Text);

/// <summary>
/// What the analysis service proposes. Everything here is a <em>proposal</em>: nothing takes effect until a person
/// approves it. <see cref="Category"/> and <see cref="Summary"/> are null when the language model was unavailable
/// (<see cref="ModelUsed"/> is false); the rule-based <see cref="PiiFindings"/> are always present.
/// </summary>
public sealed record EvidenceAnalysis(
    string? Category,
    string? Summary,
    double Confidence,
    bool ModelUsed,
    IReadOnlyList<PiiFinding> PiiFindings);

/// <summary>The fixed list of categories the model may choose from (AGENTS.md section 7).</summary>
public static class EvidenceCategories
{
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All =
        ["Photograph", "Report", "Invoice", "Identity document", "Correspondence", Other];

    /// <summary>The canonical spelling of <paramref name="candidate"/>, or <see cref="Other"/> if it is not in the list.</summary>
    public static string Normalize(string? candidate) =>
        All.FirstOrDefault(c => string.Equals(c, candidate?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Other;
}
