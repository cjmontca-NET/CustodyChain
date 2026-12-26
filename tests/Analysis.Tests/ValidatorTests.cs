using Analysis.Api.Detection;

namespace Analysis.Tests;

public class ValidatorTests
{
    [Theory]
    [InlineData("12345678Z")]
    [InlineData("12345678-Z")]
    [InlineData("12345678 z")]
    [InlineData("00000000T")]
    [InlineData("99999999R")]
    public void Valid_dni_numbers_are_accepted(string value) => Assert.True(Validators.IsValidDni(value));

    [Theory]
    [InlineData("12345678A")] // wrong check letter
    [InlineData("12345678")] // no letter
    [InlineData("1234567Z")] // too short
    [InlineData("123456789Z")] // too long
    [InlineData("1234567AZ")] // letter inside the number
    [InlineData("")]
    [InlineData(null)]
    public void Invalid_dni_numbers_are_rejected(string? value) => Assert.False(Validators.IsValidDni(value));

    [Theory]
    [InlineData("X1234567L")]
    [InlineData("Y1234567X")]
    [InlineData("Z1234567R")]
    [InlineData("x1234567l")]
    public void Valid_nie_numbers_are_accepted(string value) => Assert.True(Validators.IsValidNie(value));

    [Theory]
    [InlineData("X1234567A")] // wrong check letter
    [InlineData("A1234567L")] // not X, Y or Z
    [InlineData("X123456L")] // too short
    [InlineData("12345678Z")] // a DNI is not a NIE
    public void Invalid_nie_numbers_are_rejected(string value) => Assert.False(Validators.IsValidNie(value));

    [Fact]
    public void A_dni_is_not_accepted_as_nie_and_the_combined_check_accepts_both()
    {
        Assert.False(Validators.IsValidNie("12345678Z"));
        Assert.True(Validators.IsValidDniOrNie("12345678Z"));
        Assert.True(Validators.IsValidDniOrNie("X1234567L"));
        Assert.False(Validators.IsValidDniOrNie("X1234567A"));
    }

    [Theory]
    [InlineData("ES9121000418450200051332")]
    [InlineData("ES91 2100 0418 4502 0005 1332")]
    [InlineData("es9121000418450200051332")]
    [InlineData("GB82WEST12345698765432")]
    [InlineData("DE89370400440532013000")]
    [InlineData("FR1420041010050500013M02606")]
    [InlineData("NL91ABNA0417164300")]
    public void Valid_ibans_are_accepted(string value) => Assert.True(Validators.IsValidIban(value));

    [Theory]
    [InlineData("ES9121000418450200051333")] // checksum off by one digit
    [InlineData("ES9221000418450200051332")] // check digits tampered
    [InlineData("ES912100041845020005133")] // one character short for Spain (23 instead of 24)
    [InlineData("ES91210004184502000513321")] // one character long
    [InlineData("1234567890123456")] // no country code
    [InlineData("ES91-2100-0418")] // far too short
    [InlineData("")]
    [InlineData(null)]
    public void Invalid_ibans_are_rejected(string? value) => Assert.False(Validators.IsValidIban(value));

    [Fact]
    public void An_iban_of_an_unlisted_country_is_checked_by_checksum_alone()
    {
        // Brazil is not in the length table: structure and mod 97 still apply.
        Assert.True(Validators.IsValidIban("BR1800360305000010009795493C1"));
        Assert.False(Validators.IsValidIban("BR1900360305000010009795493C1"));
    }
}
