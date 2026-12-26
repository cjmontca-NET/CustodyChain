using System.Globalization;

namespace Analysis.Api.Detection;

/// <summary>
/// Pure validators for identifiers that carry their own checksum. "Don't use an LLM for what a regex can validate":
/// these are exact, instant and testable, so they decide, and the model never gets a vote on them.
/// </summary>
public static class Validators
{
    private const string DniLetters = "TRWAGMYFPDXBNJZSQVHLCKE";

    /// <summary>Total IBAN length per country, for the countries this demo's domain is likely to see.</summary>
    private static readonly Dictionary<string, int> IbanLengths = new(StringComparer.Ordinal)
    {
        ["AD"] = 24, ["AT"] = 20, ["BE"] = 16, ["CH"] = 21, ["DE"] = 22, ["DK"] = 18, ["ES"] = 24, ["FI"] = 18,
        ["FR"] = 27, ["GB"] = 22, ["IE"] = 22, ["IT"] = 27, ["LU"] = 20, ["NL"] = 18, ["NO"] = 15, ["PL"] = 28,
        ["PT"] = 25, ["SE"] = 24,
    };

    /// <summary>8 digits plus the check letter (number mod 23). Spaces and hyphens are ignored.</summary>
    public static bool IsValidDni(string? value)
    {
        var s = Compact(value);
        if (s.Length != 9 || !s[..8].All(char.IsAsciiDigit) || !char.IsAsciiLetter(s[8]))
        {
            return false;
        }

        var number = int.Parse(s[..8], CultureInfo.InvariantCulture);
        return DniLetters[number % 23] == char.ToUpperInvariant(s[8]);
    }

    /// <summary>X, Y or Z, 7 digits and the check letter. X/Y/Z stand for 0/1/2 in the checksum.</summary>
    public static bool IsValidNie(string? value)
    {
        var s = Compact(value);
        if (s.Length != 9 || !s[1..8].All(char.IsAsciiDigit) || !char.IsAsciiLetter(s[8]))
        {
            return false;
        }

        var prefix = char.ToUpperInvariant(s[0]) switch { 'X' => '0', 'Y' => '1', 'Z' => '2', _ => '\0' };
        if (prefix == '\0')
        {
            return false;
        }

        var number = int.Parse(prefix + s[1..8], CultureInfo.InvariantCulture);
        return DniLetters[number % 23] == char.ToUpperInvariant(s[8]);
    }

    public static bool IsValidDniOrNie(string? value) => IsValidDni(value) || IsValidNie(value);

    /// <summary>ISO 13616: structure, per-country length where known, and the mod-97 checksum.</summary>
    public static bool IsValidIban(string? value)
    {
        var iban = Compact(value, keepHyphen: false).ToUpperInvariant();
        if (iban.Length is < 15 or > 34
            || !char.IsAsciiLetterUpper(iban[0]) || !char.IsAsciiLetterUpper(iban[1])
            || !char.IsAsciiDigit(iban[2]) || !char.IsAsciiDigit(iban[3])
            || !iban.All(char.IsAsciiLetterOrDigit))
        {
            return false;
        }

        if (IbanLengths.TryGetValue(iban[..2], out var expected) && iban.Length != expected)
        {
            return false;
        }

        // Move the first four characters to the end, turn letters into 10..35 and check the number mod 97 = 1,
        // folding digit by digit so no big integer is needed.
        var remainder = 0;
        foreach (var c in string.Concat(iban.AsSpan(4), iban.AsSpan(0, 4)))
        {
            var digits = char.IsAsciiDigit(c) ? c - '0' : c - 'A' + 10;
            remainder = digits < 10 ? (remainder * 10 + digits) % 97 : (remainder * 100 + digits) % 97;
        }

        return remainder == 1;
    }

    private static string Compact(string? value, bool keepHyphen = false) =>
        string.Concat((value ?? string.Empty).Where(c => c != ' ' && (keepHyphen || c != '-')));
}
