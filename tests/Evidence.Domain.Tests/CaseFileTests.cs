using Evidence.Domain;

namespace Evidence.Domain.Tests;

public class CaseFileTests
{
    private static readonly DateTimeOffset Now = new(2027, 3, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly Sha256Hash HashA = Sha256Hash.Parse(new string('a', 64));
    private static readonly Sha256Hash HashB = Sha256Hash.Parse(new string('b', 64));

    private static CaseFile NewCase() =>
        CaseFile.Create(CaseFileReference.Create(2027, 123), "  Inspection 42  ", "ana", Now);

    [Fact]
    public void Create_starts_open_and_trims_title()
    {
        var c = NewCase();

        Assert.Equal(CaseFileStatus.Open, c.Status);
        Assert.Equal("Inspection 42", c.Title);
        Assert.Equal("CF-2027-000123", c.Reference.Value);
        Assert.Empty(c.Items);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_rejects_blank_title(string title) =>
        Assert.Throws<ArgumentException>(() =>
            CaseFile.Create(CaseFileReference.Create(2027, 1), title, "ana", Now));

    [Fact]
    public void AddEvidence_registers_item_with_hash_as_blob_name()
    {
        var c = NewCase();

        var item = c.AddEvidence("photo.jpg", "image/jpeg", 2048, HashA, "ana", Now);

        Assert.Single(c.Items);
        Assert.Equal(c.Id, item.CaseFileId);
        Assert.Equal(HashA, item.Sha256);
        Assert.Equal(HashA.Value, item.BlobName);
        Assert.Equal(RedactionStatus.None, item.RedactionStatus);
        Assert.Null(item.DerivedFromId);
    }

    [Fact]
    public void AddEvidence_rejects_duplicate_hash_in_same_case_file()
    {
        var c = NewCase();
        c.AddEvidence("a.pdf", "application/pdf", 10, HashA, "ana", Now);

        var ex = Assert.Throws<DuplicateEvidenceException>(() =>
            c.AddEvidence("copy-of-a.pdf", "application/pdf", 10, HashA, "ana", Now));

        Assert.Equal(HashA, ex.Hash);
        Assert.Single(c.Items);
    }

    [Fact]
    public void AddEvidence_accepts_same_hash_in_a_different_case_file()
    {
        var first = NewCase();
        var second = NewCase();

        first.AddEvidence("a.pdf", "application/pdf", 10, HashA, "ana", Now);
        second.AddEvidence("a.pdf", "application/pdf", 10, HashA, "ana", Now);

        Assert.Single(first.Items);
        Assert.Single(second.Items);
    }

    [Fact]
    public void Sealed_case_file_rejects_new_evidence()
    {
        var c = NewCase();
        c.AddEvidence("a.pdf", "application/pdf", 10, HashA, "ana", Now);
        c.Seal();

        Assert.Equal(CaseFileStatus.Sealed, c.Status);
        Assert.Throws<CaseFileSealedException>(() =>
            c.AddEvidence("b.pdf", "application/pdf", 10, HashB, "ana", Now));
        Assert.Single(c.Items);
    }

    [Fact]
    public void Seal_twice_is_rejected() 
    {
        var c = NewCase();
        c.Seal();

        Assert.Throws<CaseFileSealedException>(c.Seal);
    }

    [Fact]
    public void AddEvidence_rejects_negative_size() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NewCase().AddEvidence("a.pdf", "application/pdf", -1, HashA, "ana", Now));
}
