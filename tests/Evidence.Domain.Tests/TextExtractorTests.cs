using System.Text;
using Evidence.Application;
using Evidence.Infrastructure.Analysis;

namespace Evidence.Domain.Tests;

public class TextExtractorTests
{
    private readonly TextExtractor _extractor = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("text/plain", "a.txt", true)]
    [InlineData("text/csv; charset=utf-8", "a.csv", true)]
    [InlineData("text/markdown", "a.md", true)]
    [InlineData("application/pdf", "a.pdf", true)]
    [InlineData("APPLICATION/PDF", "a.pdf", true)]
    [InlineData("application/octet-stream", "scan.PDF", true)]
    [InlineData("application/octet-stream", "blob.bin", false)]
    [InlineData("image/jpeg", "photo.jpg", false)]
    [InlineData("video/mp4", "clip.mp4", false)]
    [InlineData("application/zip", "x.zip", false)]
    public void Only_text_and_pdf_can_be_extracted(string contentType, string fileName, bool expected) =>
        Assert.Equal(expected, _extractor.CanExtract(contentType, fileName));

    [Fact]
    public async Task Text_is_decoded_as_utf8_with_one_newline_convention_and_no_bom()
    {
        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes("línea 1\r\nlínea 2\rlínea 3\n\0fin")).ToArray();

        var text = await _extractor.ExtractAsync(new MemoryStream(bytes), "text/plain", "a.txt", Ct);

        Assert.Equal("línea 1\nlínea 2\nlínea 3\nfin", text);
    }

    [Fact]
    public async Task Extraction_is_deterministic()
    {
        var pdf = TextRedactorTests.BuildPdf("Primera linea", "Segunda linea con Marta Vidal");

        var first = await _extractor.ExtractAsync(new MemoryStream(pdf), "application/pdf", "a.pdf", Ct);
        var second = await _extractor.ExtractAsync(new MemoryStream(pdf), "application/pdf", "a.pdf", Ct);

        Assert.Equal(first, second);
        Assert.Contains("Segunda linea con Marta Vidal", first);
    }

    [Fact]
    public async Task A_corrupt_pdf_is_reported_as_unsupported_not_as_a_crash() =>
        await Assert.ThrowsAsync<UnsupportedEvidenceTypeException>(() => _extractor.ExtractAsync(
            new MemoryStream(Encoding.ASCII.GetBytes("%PDF-1.4 this is not a pdf")), "application/pdf", "a.pdf", Ct));

    [Fact]
    public async Task A_type_that_cannot_be_extracted_is_refused() =>
        await Assert.ThrowsAsync<UnsupportedEvidenceTypeException>(() => _extractor.ExtractAsync(
            new MemoryStream([1, 2, 3]), "image/png", "a.png", Ct));

    [Fact]
    public async Task An_oversized_file_is_refused_without_reading_it_all()
    {
        await using var huge = new ZeroStream(TextExtractor.MaxBytes + 1L);

        await Assert.ThrowsAsync<UnsupportedEvidenceTypeException>(() =>
            _extractor.ExtractAsync(huge, "text/plain", "big.txt", Ct));
        Assert.True(huge.Position <= TextExtractor.MaxBytes + 81920, "stopped reading soon after the limit");
    }

    /// <summary>A stream of zeros of a given length that never allocates it.</summary>
    private sealed class ZeroStream(long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - _position);
            Array.Clear(buffer, offset, n);
            _position += n;
            return n;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var n = (int)Math.Min(buffer.Length, length - _position);
            buffer.Span[..n].Clear();
            _position += n;
            return ValueTask.FromResult(n);
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
