using System.Text;
using Evidence.Application;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Evidence.Infrastructure.Analysis;

/// <summary>Plain text and text-based PDFs (no OCR: a scanned image has no text to find).</summary>
public sealed class TextExtractor : ITextExtractor
{
    /// <summary>Larger files are refused: the whole text is held in memory and sent to the model service.</summary>
    public const int MaxBytes = 20 * 1024 * 1024;

    public bool CanExtract(string contentType, string fileName) => IsPdf(contentType, fileName) || IsText(contentType);

    public async Task<string> ExtractAsync(Stream content, string contentType, string fileName, CancellationToken ct)
    {
        // PdfPig needs a seekable stream; the cap also keeps one request from exhausting memory.
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
            {
                throw new UnsupportedEvidenceTypeException($"The file is larger than {MaxBytes / (1024 * 1024)} MB and cannot be analysed.");
            }

            buffer.Write(chunk, 0, read);
        }

        buffer.Position = 0;
        if (IsPdf(contentType, fileName))
        {
            return ExtractPdf(buffer);
        }

        if (IsText(contentType))
        {
            return Normalize(new UTF8Encoding(false).GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
        }

        throw new UnsupportedEvidenceTypeException($"Content type '{contentType}' cannot be analysed.");
    }

    private static string ExtractPdf(Stream pdf)
    {
        try
        {
            using var document = PdfDocument.Open(pdf);
            var pages = document.GetPages().Select(page => ContentOrderTextExtractor.GetText(page));
            return Normalize(string.Join("\n\n", pages));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new UnsupportedEvidenceTypeException($"The PDF could not be read: {ex.Message}");
        }
    }

    /// <summary>One newline convention, no BOM, no NULs: keeps the text (and the offsets into it) stable.</summary>
    private static string Normalize(string text) =>
        text.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\0", string.Empty, StringComparison.Ordinal);

    private static bool IsPdf(string contentType, string fileName) =>
        contentType.StartsWith("application/pdf", StringComparison.OrdinalIgnoreCase)
        || (contentType.StartsWith("application/octet-stream", StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));

    private static bool IsText(string contentType) => contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase);
}
