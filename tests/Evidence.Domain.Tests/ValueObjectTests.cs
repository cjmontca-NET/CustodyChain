using Evidence.Domain;

namespace Evidence.Domain.Tests;

public class ValueObjectTests
{
    [Fact]
    public void Sha256Hash_normalises_to_lowercase()
    {
        var hash = Sha256Hash.Parse(new string('A', 64));

        Assert.Equal(new string('a', 64), hash.Value);
        Assert.Equal(Sha256Hash.Parse(new string('a', 64)), hash);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void Sha256Hash_rejects_invalid_input(string? input)
    {
        Assert.False(Sha256Hash.TryParse(input, out _));
        Assert.Throws<FormatException>(() => Sha256Hash.Parse(input!));
    }

    [Fact]
    public void Sha256Hash_FromBytes_requires_32_bytes() =>
        Assert.Throws<ArgumentException>(() => Sha256Hash.FromBytes(new byte[31]));

    [Fact]
    public void CaseFileReference_formats_with_zero_padding() =>
        Assert.Equal("CF-2027-000123", CaseFileReference.Create(2027, 123).Value);

    [Theory]
    [InlineData("CF-2027-000123", true)]
    [InlineData("CF-27-000123", false)]
    [InlineData("cf-2027-000123", false)]
    [InlineData("CF-2027-0001234", false)]
    public void CaseFileReference_parse_validates_format(string value, bool valid)
    {
        if (valid)
        {
            Assert.Equal(value, CaseFileReference.Parse(value).Value);
        }
        else
        {
            Assert.Throws<FormatException>(() => CaseFileReference.Parse(value));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1_000_000)]
    public void CaseFileReference_rejects_out_of_range_number(long number) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => CaseFileReference.Create(2027, number));
}
