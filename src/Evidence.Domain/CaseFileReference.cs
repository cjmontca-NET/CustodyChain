using System.Text.RegularExpressions;

namespace Evidence.Domain;

/// <summary>Human-readable case file reference such as <c>CF-2027-000123</c>.</summary>
public readonly partial record struct CaseFileReference
{
    public string Value { get; }

    private CaseFileReference(string value) => Value = value;

    public static CaseFileReference Create(int year, long number)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 1000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(year, 9999);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, 999_999);

        return new CaseFileReference($"CF-{year:D4}-{number:D6}");
    }

    public static CaseFileReference Parse(string value)
    {
        if (!Pattern().IsMatch(value))
        {
            throw new FormatException("A case file reference must look like CF-2027-000123.");
        }

        return new CaseFileReference(value);
    }

    public override string ToString() => Value ?? string.Empty;

    [GeneratedRegex(@"^CF-\d{4}-\d{6}$")]
    private static partial Regex Pattern();
}
