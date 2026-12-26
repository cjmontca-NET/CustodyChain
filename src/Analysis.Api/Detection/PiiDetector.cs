using System.Text.RegularExpressions;
using Analysis.Contracts;

namespace Analysis.Api.Detection;

/// <summary>
/// Deterministic personal-data detection: regular expressions find candidates, <see cref="Validators"/> decide.
/// Its findings are always kept; the language model only adds what a pattern cannot express (names, addresses).
/// </summary>
public sealed partial class PiiDetector
{
    // Identity number with its check letter, optionally separated: 12345678Z, 12345678-Z, X1234567L.
    [GeneratedRegex(@"(?<![\p{L}\d])(?:\d{8}|[XYZxyz]\d{7})[\- ]?\p{L}(?![\p{L}\d])", RegexOptions.CultureInvariant)]
    private static partial Regex IdentityNumber();

    // Country code, check digits and up to 30 more characters in groups of four: ES91 2100 0418 4502 0005 1332.
    [GeneratedRegex(@"(?<![\p{L}\d])[A-Za-z]{2}\d{2}(?:[ ]?[A-Za-z0-9]{1,4}){3,8}(?![\p{L}\d])", RegexOptions.CultureInvariant)]
    private static partial Regex IbanCandidate();

    [GeneratedRegex(@"(?<![\w.+-])[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}(?![\w-])", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    // Spanish numbers: 9 digits starting with 6-9, optional +34 / 0034 prefix, optional separators.
    [GeneratedRegex(@"(?<![\w+])(?:(?:\+|00)34[ \-]?)?[6-9]\d{2}[ \-]?\d{3}[ \-]?\d{3}(?![\w])", RegexOptions.CultureInvariant)]
    private static partial Regex Phone();

    /// <summary>
    /// All validated findings, ordered by position. When two overlap (a phone-like run inside an IBAN) the one that
    /// carries a checksum wins: IBAN, then identity number, then email, then phone.
    /// </summary>
    public IReadOnlyList<PiiFinding> Detect(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var candidates = new List<PiiFinding>();
        candidates.AddRange(FindIbans(text));
        candidates.AddRange(IdentityNumber().Matches(text)
            .Where(m => Validators.IsValidDniOrNie(m.Value))
            .Select(m => new PiiFinding(PiiType.DniNie, m.Index, m.Length, 0.99, PiiSource.Rule)));
        candidates.AddRange(Email().Matches(text)
            .Select(m => new PiiFinding(PiiType.Email, m.Index, m.Length, 0.95, PiiSource.Rule)));
        candidates.AddRange(Phone().Matches(text)
            .Select(m => new PiiFinding(PiiType.Phone, m.Index, m.Length, 0.8, PiiSource.Rule)));

        // Candidates were added in priority order, so a stable pass keeps the strongest of any overlapping pair.
        var kept = new List<PiiFinding>();
        foreach (var candidate in candidates)
        {
            if (!kept.Any(k => k.Overlaps(candidate)))
            {
                kept.Add(candidate);
            }
        }

        return kept.OrderBy(f => f.Start).ToList();
    }

    /// <summary>
    /// The candidate pattern cannot tell where an IBAN ends when it is followed by a short word ("... 1332 y"),
    /// so trailing groups are dropped until the checksum holds.
    /// </summary>
    private static IEnumerable<PiiFinding> FindIbans(string text)
    {
        foreach (var match in IbanCandidate().Matches(text).Cast<Match>())
        {
            var value = match.Value;
            while (value.Length >= 15)
            {
                if (Validators.IsValidIban(value))
                {
                    yield return new PiiFinding(PiiType.Iban, match.Index, value.Length, 0.99, PiiSource.Rule);
                    break;
                }

                var lastSpace = value.LastIndexOf(' ');
                if (lastSpace < 0)
                {
                    break;
                }

                value = value[..lastSpace];
            }
        }
    }
}
