using Analysis.Api.Agent;
using Analysis.Contracts;

namespace Analysis.Tests;

public class AnalysisGuardrailsTests
{
    private static readonly IReadOnlyList<PiiFinding> NoRules = [];

    private static ModelOutput Output(
        string category = "Report", string summary = "Un informe.", double confidence = 0.8, params ModelFinding[] findings) =>
        new(category, summary, confidence, findings);

    [Theory]
    [InlineData("Report", "Report")]
    [InlineData("report", "Report")]
    [InlineData("  INVOICE ", "Invoice")]
    [InlineData("identity document", "Identity document")]
    [InlineData("Photograph", "Photograph")]
    [InlineData("Contract", "Other")] // not in the fixed list
    [InlineData("", "Other")]
    [InlineData(null, "Other")]
    public void The_category_is_always_one_of_the_fixed_list(string? category, string expected)
    {
        var result = AnalysisGuardrails.Apply(Output(category!), "text", NoRules);

        Assert.Equal(expected, result.Category);
        Assert.Contains(result.Category, EvidenceCategories.All);
    }

    [Theory]
    [InlineData(1.7, 1)]
    [InlineData(-3, 0)]
    [InlineData(0.42, 0.42)]
    [InlineData(double.NaN, 0)]
    [InlineData(double.PositiveInfinity, 1)]
    public void Confidence_is_clamped_to_zero_one(double raw, double expected) =>
        Assert.Equal(expected, AnalysisGuardrails.Apply(Output(confidence: raw), "text", NoRules).Confidence);

    [Fact]
    public void The_summary_is_trimmed_collapsed_and_capped()
    {
        var messy = "  Un   informe\n\ncon   espacios. " + new string('x', 1000);

        var summary = AnalysisGuardrails.Apply(Output(summary: messy), "t", NoRules).Summary!;

        Assert.StartsWith("Un informe con espacios.", summary);
        Assert.True(summary.Length <= AnalysisGuardrails.MaxSummaryLength + 1);
        Assert.Null(AnalysisGuardrails.Apply(Output(summary: "   "), "t", NoRules).Summary);
    }

    [Fact]
    public void Model_findings_are_located_in_the_text_never_trusted_for_offsets()
    {
        const string text = "El inspector Luis Pérez visitó la nave. Luis Pérez firmó el acta.";

        var result = AnalysisGuardrails.Apply(
            Output(findings: new ModelFinding("Name", "Luis Pérez", 0.9)), text, NoRules);

        Assert.Equal([13, 40], result.PiiFindings.Select(f => f.Start));
        Assert.All(result.PiiFindings, f =>
        {
            Assert.Equal("Luis Pérez", text.Substring(f.Start, f.Length));
            Assert.Equal(PiiType.Name, f.Type);
            Assert.Equal(PiiSource.Model, f.Source);
        });
    }

    [Theory]
    [InlineData("Name", PiiType.Name)]
    [InlineData("name", PiiType.Name)]
    [InlineData("person", PiiType.Name)]
    [InlineData("Person name", PiiType.Name)]
    [InlineData("persona", PiiType.Name)]
    [InlineData("Address", PiiType.Address)]
    [InlineData("address", PiiType.Address)]
    [InlineData("postal address", PiiType.Address)]
    [InlineData("dirección", PiiType.Address)]
    [InlineData("domicilio", PiiType.Address)]
    public void The_labels_a_real_model_uses_are_recognised(string label, PiiType expected)
    {
        var result = AnalysisGuardrails.Apply(
            Output(findings: new ModelFinding(label, "Calle Mayor 5", 0.7)), "Vive en Calle Mayor 5.", NoRules);

        Assert.Equal(expected, Assert.Single(result.PiiFindings).Type);
    }

    [Theory]
    [InlineData("organization")]
    [InlineData("date")]
    [InlineData("")]
    [InlineData(null)]
    public void Labels_that_are_not_a_name_or_an_address_are_ignored(string? label) =>
        Assert.Empty(AnalysisGuardrails.Apply(
            Output(findings: new ModelFinding(label!, "Calle Mayor 5", 0.7)), "Vive en Calle Mayor 5.", NoRules).PiiFindings);

    [Theory]
    [InlineData(0, 0.5)] // the model did not score it
    [InlineData(-1, 0.5)]
    [InlineData(double.NaN, 0.5)]
    [InlineData(0.8, 0.8)]
    [InlineData(4, 1)]
    public void A_missing_model_confidence_means_unsure_not_impossible(double raw, double expected)
    {
        var result = AnalysisGuardrails.Apply(
            Output(findings: new ModelFinding("Name", "Ana", raw)), "Hola Ana.", NoRules);

        Assert.Equal(expected, Assert.Single(result.PiiFindings).Confidence);
    }

    [Fact]
    public void Findings_quoting_text_that_is_not_in_the_document_are_dropped()
    {
        var result = AnalysisGuardrails.Apply(
            Output(findings: [new ModelFinding("Name", "Nobody Here", 0.9), new ModelFinding("Address", "Calle Falsa 123", 0.9)]),
            "A short document.", NoRules);

        Assert.Empty(result.PiiFindings);
    }

    [Fact]
    public void Everything_a_validator_can_decide_is_ignored_when_the_model_reports_it()
    {
        const string text = "ID 12345678A and mail bob@example.org";

        var result = AnalysisGuardrails.Apply(
            Output(findings:
            [
                new ModelFinding("DNI/NIE", "12345678A", 1), // fails the checksum; the model does not get to overrule it
                new ModelFinding("Email", "bob@example.org", 1),
                new ModelFinding("Iban", "ES00", 1),
            ]),
            text, NoRules);

        Assert.Empty(result.PiiFindings);
    }

    [Fact]
    public void Rule_findings_are_always_kept_and_win_over_overlapping_model_findings()
    {
        const string text = "Contact Ana Ruiz at ana@example.org please";
        var rule = new PiiFinding(PiiType.Email, 20, 15, 0.95, PiiSource.Rule);

        var result = AnalysisGuardrails.Apply(
            Output(findings:
            [
                new ModelFinding("Name", "Ana Ruiz", 0.9),
                new ModelFinding("Address", "ana@example.org", 0.9), // overlaps the e-mail the rule found
            ]),
            text, [rule]);

        Assert.Equal(
            [(PiiType.Name, PiiSource.Model, "Ana Ruiz"), (PiiType.Email, PiiSource.Rule, "ana@example.org")],
            result.PiiFindings.Select(f => (f.Type, f.Source, text.Substring(f.Start, f.Length))));
    }

    [Fact]
    public void Overlapping_model_findings_are_deduplicated_keeping_the_longest()
    {
        const string text = "Vive en Calle Mayor 5, Madrid con Pedro Gil.";

        var result = AnalysisGuardrails.Apply(
            Output(findings:
            [
                new ModelFinding("Address", "Calle Mayor 5", 0.7),
                new ModelFinding("Address", "Calle Mayor 5, Madrid", 0.9),
                new ModelFinding("Name", "Pedro Gil", 0.9),
            ]),
            text, NoRules);

        Assert.Equal(
            ["Calle Mayor 5, Madrid", "Pedro Gil"],
            result.PiiFindings.Select(f => text.Substring(f.Start, f.Length)));
    }

    [Fact]
    public void Every_finding_lies_inside_the_text_whatever_the_model_says()
    {
        const string text = "short";
        var huge = new string('a', AnalysisGuardrails.MaxFindingTextLength + 1);

        var result = AnalysisGuardrails.Apply(
            Output(findings: [new ModelFinding("Name", huge, 1), new ModelFinding("Name", "", 1), new ModelFinding("Name", "short", 2)]),
            text, NoRules);

        var only = Assert.Single(result.PiiFindings);
        Assert.Equal((0, 5, 1.0), (only.Start, only.Length, only.Confidence)); // confidence clamped too
    }

    [Fact]
    public void Findings_cannot_flood_the_result()
    {
        var text = string.Join(' ', Enumerable.Repeat("Ana", 500));

        var result = AnalysisGuardrails.Apply(Output(findings: new ModelFinding("Name", "Ana", 1)), text, NoRules);

        Assert.Equal(AnalysisGuardrails.MaxOccurrencesPerFinding, result.PiiFindings.Count);
    }

    [Fact]
    public void A_missing_model_answer_degrades_to_the_rule_findings()
    {
        var rule = new PiiFinding(PiiType.Iban, 3, 24, 0.99, PiiSource.Rule);

        var result = AnalysisGuardrails.Apply(null, "x", [rule]);

        Assert.False(result.ModelUsed);
        Assert.Null(result.Category);
        Assert.Null(result.Summary);
        Assert.Same(rule, Assert.Single(result.PiiFindings));
    }
}
