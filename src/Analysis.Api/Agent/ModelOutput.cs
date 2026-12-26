using System.ComponentModel;

namespace Analysis.Api.Agent;

/// <summary>
/// The typed answer the model is asked for (it becomes the JSON schema of the request). It is untrusted input:
/// <see cref="AnalysisGuardrails"/> turns it into a safe <c>EvidenceAnalysis</c>.
/// </summary>
[Description("Analysis of one document.")]
public sealed record ModelOutput(
    [property: Description("Exactly one of: Photograph, Report, Invoice, Identity document, Correspondence, Other.")]
    string Category,
    [property: Description("One or two sentences in Spanish describing what the document is. No personal data.")]
    string Summary,
    [property: Description("Your confidence in the category, from 0 to 1.")]
    double Confidence,
    [property: Description("Names of people and postal addresses found in the document. Empty if none.")]
    IReadOnlyList<ModelFinding>? Findings);

[Description("A person name or a postal address, copied verbatim from the document.")]
public sealed record ModelFinding(
    [property: Description("Either 'Name' or 'Address'.")]
    string Type,
    [property: Description("The exact text as written in the document, character for character.")]
    string Text,
    [property: Description("Your confidence from 0 to 1.")]
    double Confidence);
