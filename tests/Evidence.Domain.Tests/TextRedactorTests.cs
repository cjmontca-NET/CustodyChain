using System.Text;
using Evidence.Application;
using Evidence.Infrastructure.Analysis;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Writer;

namespace Evidence.Domain.Tests;

public class TextRedactorTests
{
    private readonly TextRedactor _redactor = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static RedactionSpan Span(string text, string secret, string type = "Name") =>
        new(type, text.IndexOf(secret, StringComparison.Ordinal), secret.Length, 0.9, "Rule");

    private static string AllPdfText(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join("\n", document.GetPages().Select(p => ContentOrderTextExtractor.GetText(p)));
    }

    // ------------------------------------------------------------------ plain text

    [Fact]
    public async Task Text_spans_are_replaced_by_one_marker_and_the_rest_is_untouched()
    {
        const string text = "Titular: Marta Vidal, DNI 12345678Z.";

        var result = await _redactor.RedactAsync(
            text, "acta.txt", "text/plain", [Span(text, "Marta Vidal"), Span(text, "12345678Z", "DniNie")], Ct);

        Assert.Equal("Titular: [REDACTED], DNI [REDACTED].", Encoding.UTF8.GetString(result.Content));
        Assert.Equal("text/plain", result.ContentType);
        Assert.Equal("acta.redacted.txt", result.FileName);
    }

    [Fact]
    public async Task Overlapping_and_adjacent_spans_become_a_single_marker_that_hides_the_length()
    {
        const string text = "aaa SECRETVALUE bbb";
        var spans = new[]
        {
            new RedactionSpan("Name", 4, 6, 1, "Rule"), // SECRET
            new RedactionSpan("Name", 7, 8, 1, "Rule"), // ECRETVAL (overlaps)... up to the end of VALUE
            new RedactionSpan("Name", 10, 5, 1, "Rule"),
        };

        var result = await _redactor.RedactAsync(text, "a.txt", "text/plain", spans, Ct);

        Assert.Equal("aaa [REDACTED] bbb", Encoding.UTF8.GetString(result.Content));
    }

    [Fact]
    public async Task No_spans_gives_an_identical_copy()
    {
        var result = await _redactor.RedactAsync("nothing to hide", "a.txt", "text/plain", [], Ct);

        Assert.Equal("nothing to hide", Encoding.UTF8.GetString(result.Content));
    }

    [Theory]
    [InlineData(-1, 3)]
    [InlineData(0, 0)]
    [InlineData(3, 5)] // runs past the end of the 5-character text
    [InlineData(10, 1)]
    public async Task A_span_outside_the_text_refuses_to_produce_a_partial_redaction(int start, int length) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => _redactor.RedactAsync(
            "hello", "a.txt", "text/plain", [new RedactionSpan("Name", start, length, 1, "Rule")], Ct));

    [Theory]
    [InlineData("report.txt", "report.redacted.txt")]
    [InlineData("a.b.c.md", "a.b.c.redacted.md")]
    [InlineData("noext", "noext.redacted.txt")]
    public async Task The_copy_is_named_after_the_original_and_says_it_is_redacted(string original, string expected)
    {
        var result = await _redactor.RedactAsync("x", original, "text/plain", [], Ct);

        Assert.Equal(expected, result.FileName);
    }

    // ------------------------------------------------------------------ PDF

    [Fact]
    public async Task Pdf_redaction_removes_the_text_it_blacks_out()
    {
        const string text = "Informe de inspección.\nTitular: Marta Vidal con DNI 12345678Z.\nFin del informe.";

        var result = await _redactor.RedactAsync(
            text, "acta.pdf", "application/pdf", [Span(text, "Marta Vidal"), Span(text, "12345678Z", "DniNie")], Ct);

        var extracted = AllPdfText(result.Content);
        Assert.Equal("application/pdf", result.ContentType);
        Assert.Equal("acta.redacted.pdf", result.FileName);
        Assert.DoesNotContain("Marta", extracted);
        Assert.DoesNotContain("Vidal", extracted);
        Assert.DoesNotContain("12345678Z", extracted);
        Assert.Contains("Informe de inspección.", extracted);
        Assert.Contains("Fin del informe.", extracted);
        Assert.Contains("Titular:", extracted);

        // Nowhere in the raw file either, whatever the encoding of the content streams.
        var raw = Encoding.Latin1.GetString(result.Content);
        Assert.DoesNotContain("Vidal", raw);
        Assert.DoesNotContain("12345678Z", raw);
    }

    [Fact]
    public async Task A_long_pdf_flows_onto_further_pages_and_keeps_every_visible_line()
    {
        var lines = Enumerable.Range(1, 200).Select(i => $"Line {i} of the report").ToArray();
        var text = string.Join('\n', lines);

        var result = await _redactor.RedactAsync(text, "long.pdf", "application/pdf", [], Ct);

        using var document = PdfDocument.Open(result.Content);
        Assert.True(document.NumberOfPages > 1);
        var extracted = AllPdfText(result.Content);
        Assert.Contains("Line 1 of the report", extracted);
        Assert.Contains("Line 200 of the report", extracted);
    }

    [Fact]
    public async Task A_line_longer_than_the_page_is_wrapped_and_a_secret_across_the_wrap_is_still_removed()
    {
        var filler = string.Join(' ', Enumerable.Repeat("palabra", 30));
        var text = $"{filler} CONFIDENCIAL-ABC {filler}";

        var result = await _redactor.RedactAsync(text, "w.pdf", "application/pdf", [Span(text, "CONFIDENCIAL-ABC")], Ct);

        var extracted = AllPdfText(result.Content);
        Assert.DoesNotContain("CONFIDENCIAL", extracted);
        Assert.DoesNotContain("ABC", extracted);
        Assert.Contains("palabra", extracted);
    }

    [Fact]
    public async Task Characters_the_pdf_font_cannot_draw_do_not_break_the_document()
    {
        const string text = "Ñandú — “quoted” 日本語 café, año, pingüino, Ángel, ¿qué?";

        var result = await _redactor.RedactAsync(text, "u.pdf", "application/pdf", [], Ct);

        var extracted = AllPdfText(result.Content);
        Assert.Contains("Ñandú", extracted);
        Assert.Contains("café, año, pingüino, Ángel, ¿qué?", extracted);
        Assert.Contains("???", extracted); // the three CJK characters the font does not have
    }

    [Fact]
    public async Task An_empty_pdf_is_still_a_valid_document()
    {
        var result = await _redactor.RedactAsync(string.Empty, "e.pdf", "application/pdf", [], Ct);

        using var document = PdfDocument.Open(result.Content);
        Assert.True(document.NumberOfPages >= 1);
    }

    [Fact]
    public async Task A_pdf_is_recognised_by_extension_when_the_content_type_is_generic()
    {
        var result = await _redactor.RedactAsync("hello", "scan.PDF", "application/octet-stream", [], Ct);

        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(result.Content, 0, 4));
    }

    [Fact]
    public async Task Extracting_the_redacted_pdf_again_gives_text_a_second_analysis_can_work_with()
    {
        const string text = "Cliente: Marta Vidal. Factura 1234.";
        var result = await _redactor.RedactAsync(text, "f.pdf", "application/pdf", [Span(text, "Marta Vidal")], Ct);

        var again = await new TextExtractor().ExtractAsync(
            new MemoryStream(result.Content), "application/pdf", "f.redacted.pdf", Ct);

        Assert.Contains("Factura 1234.", again);
        Assert.DoesNotContain("Marta", again);
    }

    /// <summary>An ordinary PDF made without the redactor: Helvetica, ASCII only (the standard fonts lack accents).</summary>
    internal static byte[] BuildPdf(params string[] lines)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        var page = builder.AddPage(595, 842);
        var y = 780.0;
        foreach (var line in lines)
        {
            page.AddText(line, 12, new UglyToad.PdfPig.Core.PdfPoint(50, y), font);
            y -= 16;
        }

        return builder.Build();
    }
}
