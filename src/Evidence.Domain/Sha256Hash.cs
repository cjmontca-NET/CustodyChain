using System.Globalization;

namespace Evidence.Domain;

/// <summary>A SHA-256 digest, normalised to 64 lowercase hexadecimal characters.</summary>
public readonly record struct Sha256Hash
{
    public const int HexLength = 64;

    public string Value { get; }

    /// <summary>All zeros: the <c>PreviousHash</c> of the first event of a custody chain.</summary>
    public static Sha256Hash Zero { get; } = new(new string('0', HexLength));

    private Sha256Hash(string value) => Value = value;

    public static Sha256Hash FromBytes(ReadOnlySpan<byte> digest)
    {
        if (digest.Length != HexLength / 2)
        {
            throw new ArgumentException("A SHA-256 digest must be 32 bytes.", nameof(digest));
        }

        return new Sha256Hash(Convert.ToHexStringLower(digest));
    }

    public static Sha256Hash Parse(string hex)
    {
        if (!TryParse(hex, out var hash))
        {
            throw new FormatException("A SHA-256 hash must be 64 hexadecimal characters.");
        }

        return hash;
    }

    public static bool TryParse(string? hex, out Sha256Hash hash)
    {
        hash = default;
        if (hex is null || hex.Length != HexLength)
        {
            return false;
        }

        foreach (var c in hex)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        hash = new Sha256Hash(hex.ToLower(CultureInfo.InvariantCulture));
        return true;
    }

    public override string ToString() => Value ?? string.Empty;
}
