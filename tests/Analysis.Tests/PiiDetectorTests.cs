using Analysis.Api.Detection;
using Analysis.Contracts;

namespace Analysis.Tests;

public class PiiDetectorTests
{
    private readonly PiiDetector _detector = new();

    private static string Slice(string text, PiiFinding f) => text.Substring(f.Start, f.Length);

    [Fact]
    public void Finds_every_kind_with_exact_offsets()
    {
        const string text = "Contact: ana@example.org, phone +34 612 345 678, id 12345678Z, account ES91 2100 0418 4502 0005 1332.";

        var findings = _detector.Detect(text);

        Assert.Equal(
            [
                (PiiType.Email, "ana@example.org"),
                (PiiType.Phone, "+34 612 345 678"),
                (PiiType.DniNie, "12345678Z"),
                (PiiType.Iban, "ES91 2100 0418 4502 0005 1332"),
            ],
            findings.Select(f => (f.Type, Slice(text, f))));
        Assert.All(findings, f => Assert.Equal(PiiSource.Rule, f.Source));
    }

    [Fact]
    public void Findings_are_ordered_by_position()
    {
        const string text = "12345678Z then b@example.org then 600111222";
        Assert.Equal(
            [PiiType.DniNie, PiiType.Email, PiiType.Phone],
            _detector.Detect(text).Select(f => f.Type));
    }

    [Theory]
    [InlineData("id 12345678A")] // wrong check letter: not a DNI
    [InlineData("id X1234567A")]
    [InlineData("account ES9121000418450200051333")]
    [InlineData("order 12345678 shipped")] // digits without a letter
    public void Lookalikes_that_fail_their_checksum_are_not_reported(string text) =>
        Assert.DoesNotContain(_detector.Detect(text), f => f.Type is PiiType.DniNie or PiiType.Iban);

    [Fact]
    public void The_digits_of_an_iban_are_not_also_reported_as_a_phone_number()
    {
        var findings = _detector.Detect("IBAN ES9121000418450200051332 ok");

        var single = Assert.Single(findings);
        Assert.Equal(PiiType.Iban, single.Type);
    }

    [Fact]
    public void An_iban_followed_by_a_short_word_keeps_its_exact_end()
    {
        const string text = "pay to ES91 2100 0418 4502 0005 1332 y confirm";

        var iban = Assert.Single(_detector.Detect(text), f => f.Type == PiiType.Iban);

        Assert.Equal("ES91 2100 0418 4502 0005 1332", Slice(text, iban));
    }

    [Theory]
    [InlineData("612345678", "612345678")]
    [InlineData("612 34 56 78", null)] // not the 3-3-3 grouping the pattern accepts
    [InlineData("912-345-678", "912-345-678")]
    [InlineData("0034 612345678", "0034 612345678")]
    [InlineData("call 512345678", null)] // Spanish numbers start with 6, 7, 8 or 9
    [InlineData("ref 6123456789", null)] // ten digits: not a phone number
    public void Phone_numbers_follow_the_spanish_shape(string text, string? expected)
    {
        var phone = _detector.Detect(text).SingleOrDefault(f => f.Type == PiiType.Phone);

        Assert.Equal(expected, phone is null ? null : Slice(text, phone));
    }

    [Theory]
    [InlineData("write to a.b+tag@sub.example.co.uk now", "a.b+tag@sub.example.co.uk")]
    [InlineData("(maria@example.org)", "maria@example.org")]
    public void Emails_are_found_without_the_surrounding_punctuation(string text, string expected)
    {
        var email = Assert.Single(_detector.Detect(text), f => f.Type == PiiType.Email);
        Assert.Equal(expected, Slice(text, email));
    }

    [Theory]
    [InlineData("")]
    [InlineData("A plain sentence with no personal data at all.")]
    [InlineData("user@ is not an address, nor is @example.org")]
    public void Text_without_personal_data_yields_nothing(string text) => Assert.Empty(_detector.Detect(text));

    [Fact]
    public void An_identity_number_embedded_in_a_longer_word_is_ignored() =>
        Assert.Empty(_detector.Detect("code AB12345678Z9"));
}
