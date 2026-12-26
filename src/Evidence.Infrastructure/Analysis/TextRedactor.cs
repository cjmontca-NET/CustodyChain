using System.Text;
using Evidence.Application;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using System.Reflection;
using UglyToad.PdfPig.Writer;

namespace Evidence.Infrastructure.Analysis;

/// <summary>
/// Produces redacted copies. Redaction here means <em>removal</em>, never an overlay: a black rectangle drawn over
/// text that is still in the file would leave it one copy-paste away. The copy is rebuilt from the extracted text, so
/// the blacked-out characters are not in it at all. The cost is fidelity: a PDF copy keeps the text and its order but
/// not the original layout, fonts or images. That is stated in the copy's file name and in docs/ai-analysis.md.
/// <para>
/// The PDF copy is set in Liberation Mono, embedded as a resource: the standard PDF fonts cannot draw most Spanish
/// accented letters, and a monospaced font makes every character the same width, so a black box over N hidden
/// characters is exactly N columns wide without measuring text.
/// </para>
public sealed class TextRedactor : IEvidenceRedactor
{
    public const string Marker = "[REDACTED]";

    private const double PageWidth = 595, PageHeight = 842, Margin = 50, FontSize = 11, LineHeight = 14;
    private const double CharWidth = FontSize * 0.6; // Liberation Mono: every glyph advances 1229/2048 em
    private static readonly byte[] FontBytes = LoadFont();
    private static readonly int Columns = (int)((PageWidth - 2 * Margin) / CharWidth);

    public Task<RedactedDocument> RedactAsync(
        string text, string originalFileName, string contentType, IReadOnlyList<RedactionSpan> spans, CancellationToken ct)
    {
        var hidden = MarkHidden(text, spans);
        var isPdf = contentType.StartsWith("application/pdf", StringComparison.OrdinalIgnoreCase)
                    || originalFileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

        var document = isPdf
            ? new RedactedDocument(BuildPdf(text, hidden), "application/pdf", RedactedName(originalFileName, ".pdf"))
            : new RedactedDocument(BuildText(text, hidden), contentType, RedactedName(originalFileName, ".txt"));
        return Task.FromResult(document);
    }

    private static string RedactedName(string original, string fallbackExtension)
    {
        var extension = Path.GetExtension(original);
        return $"{Path.GetFileNameWithoutExtension(original)}.redacted{(extension.Length > 0 ? extension : fallbackExtension)}";
    }

    /// <summary>One flag per character. Overlapping spans simply merge; a span outside the text is a corrupt proposal.</summary>
    private static bool[] MarkHidden(string text, IReadOnlyList<RedactionSpan> spans)
    {
        var hidden = new bool[text.Length];
        foreach (var span in spans)
        {
            if (span.Start < 0 || span.Length <= 0 || span.Start + span.Length > text.Length)
            {
                throw new InvalidOperationException("A redaction span lies outside the text; refusing to produce a partial redaction.");
            }

            Array.Fill(hidden, true, span.Start, span.Length);
        }

        return hidden;
    }

    private static byte[] BuildText(string text, bool[] hidden)
    {
        var output = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (!hidden[i])
            {
                output.Append(text[i]);
            }
            else if (i == 0 || !hidden[i - 1])
            {
                output.Append(Marker); // one marker per run, however long: the length of the secret is not revealed
            }
        }

        return new UTF8Encoding(false).GetBytes(output.ToString());
    }

    private static byte[] BuildPdf(string text, bool[] hidden)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddTrueTypeFont(FontBytes);

        PdfPageBuilder? page = null;
        var y = 0.0;

        foreach (var line in Layout(text, hidden))
        {
            if (page is null || y < Margin)
            {
                page = builder.AddPage(PageWidth, PageHeight);
                page.SetTextAndFillColor(0, 0, 0);
                y = PageHeight - Margin;
            }

            foreach (var run in line)
            {
                var x = Margin + run.Column * CharWidth;
                if (run.Hidden)
                {
                    // A filled box and nothing else: the characters it stands for are not written anywhere.
                    page.DrawRectangle(new PdfPoint(x, y - 2), run.Text.Length * CharWidth, FontSize + 1, 0, fill: true);
                }
                else
                {
                    AddText(page, run.Text, new PdfPoint(x, y), font);
                }
            }

            y -= LineHeight;
        }

        // An empty document still needs a page.
        page ??= builder.AddPage(PageWidth, PageHeight);
        return builder.Build();
    }

    private static void AddText(PdfPageBuilder page, string text, PdfPoint at, PdfDocumentBuilder.AddedFont font)
    {
        try
        {
            page.AddText(text, FontSize, at, font);
        }
        catch (InvalidOperationException)
        {
            // A glyph the font does not have: fall back to '?' for anything outside printable ASCII, same width.
            page.AddText(string.Concat(text.Select(c => c is >= ' ' and <= '~' ? c : '?')), FontSize, at, font);
        }
    }

    private static byte[] LoadFont()
    {
        using var stream = typeof(TextRedactor).Assembly.GetManifestResourceStream("LiberationMono-Regular.ttf")
            ?? throw new InvalidOperationException("The embedded font is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private readonly record struct Run(int Column, string Text, bool Hidden);

    /// <summary>Wraps the text into fixed-width lines and groups each into visible and hidden runs.</summary>
    private static IEnumerable<List<Run>> Layout(string text, bool[] hidden)
    {
        var start = 0;
        while (start <= text.Length)
        {
            var end = text.IndexOf('\n', start);
            if (end < 0)
            {
                end = text.Length;
            }

            foreach (var line in Wrap(text, hidden, start, end))
            {
                yield return line;
            }

            start = end + 1;
        }
    }

    private static IEnumerable<List<Run>> Wrap(string text, bool[] hidden, int start, int end)
    {
        if (start == end)
        {
            yield return [];
            yield break;
        }

        var position = start;
        while (position < end)
        {
            var length = Math.Min(Columns, end - position);
            if (position + length < end)
            {
                // Prefer to break after a visible space so words stay whole.
                var space = -1;
                for (var i = position + length - 1; i > position; i--)
                {
                    if (text[i] == ' ' && !hidden[i])
                    {
                        space = i;
                        break;
                    }
                }

                if (space > 0)
                {
                    length = space - position + 1;
                }
            }

            yield return Runs(text, hidden, position, length);
            position += length;
        }
    }

    private static List<Run> Runs(string text, bool[] hidden, int start, int length)
    {
        var runs = new List<Run>();
        var current = new StringBuilder();
        var currentHidden = false;
        var column = 0;
        var runColumn = 0;

        for (var i = start; i < start + length; i++)
        {
            var isHidden = hidden[i];
            if (current.Length > 0 && isHidden != currentHidden)
            {
                runs.Add(new Run(runColumn, current.ToString(), currentHidden));
                current.Clear();
                runColumn = column;
            }

            currentHidden = isHidden;
            // Hidden characters are only counted (as spaces), never written.
            current.Append(isHidden ? ' ' : ToDrawable(text[i]));
            column++;
        }

        if (current.Length > 0)
        {
            runs.Add(new Run(runColumn, current.ToString(), currentHidden));
        }

        return runs;
    }

    /// <summary>Control characters become spaces; what the font surely has is kept; anything else is drawn as '?'.</summary>
    private static char ToDrawable(char c) => c switch
    {
        < ' ' => ' ',
        <= '~' => c,
        >= '\u00A0' and <= '\u017F' => c, // Latin-1 supplement and Latin Extended-A: all Spanish, Catalan, Portuguese...
        >= '\u2010' and <= '\u2026' => c, // dashes, quotation marks, bullet, ellipsis
        '\u20AC' => c, // euro sign
        _ => '?',
    };
}
