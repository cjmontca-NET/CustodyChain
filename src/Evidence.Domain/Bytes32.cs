namespace Evidence.Domain;

/// <summary>A 32-byte value as Ethereum sees it (<c>bytes32</c>): a Merkle node, root or leaf, written <c>0x</c> + 64 hex.</summary>
public readonly record struct Bytes32 : IComparable<Bytes32>
{
    public const int Length = 32;

    private readonly byte[]? _bytes;

    private Bytes32(byte[] bytes) => _bytes = bytes;

    public static Bytes32 Zero { get; } = new(new byte[Length]);

    public ReadOnlySpan<byte> Span => _bytes ?? Zero._bytes!;

    public bool IsZero => Span.IndexOfAnyExcept((byte)0) < 0;

    public static Bytes32 FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != Length)
        {
            throw new ArgumentException("A bytes32 value must be 32 bytes.", nameof(bytes));
        }

        return new Bytes32(bytes.ToArray());
    }

    public static Bytes32 FromSha256(Sha256Hash hash) => FromBytes(Convert.FromHexString(hash.Value));

    public static Bytes32 Parse(string hex)
    {
        if (!TryParse(hex, out var value))
        {
            throw new FormatException("A bytes32 value must be 0x followed by 64 hexadecimal characters.");
        }

        return value;
    }

    public static bool TryParse(string? hex, out Bytes32 value)
    {
        value = default;
        if (hex is null || hex.Length != 2 + (Length * 2) || !hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var digits = hex.AsSpan(2);
        foreach (var c in digits)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        value = new Bytes32(Convert.FromHexString(digits));
        return true;
    }

    public bool Equals(Bytes32 other) => Span.SequenceEqual(other.Span);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(Span);
        return hash.ToHashCode();
    }

    /// <summary>Big-endian unsigned comparison, i.e. Solidity's <c>a &lt; b</c> on <c>bytes32</c>.</summary>
    public int CompareTo(Bytes32 other) => Span.SequenceCompareTo(other.Span);

    public static bool operator <(Bytes32 left, Bytes32 right) => left.CompareTo(right) < 0;
    public static bool operator <=(Bytes32 left, Bytes32 right) => left.CompareTo(right) <= 0;
    public static bool operator >(Bytes32 left, Bytes32 right) => left.CompareTo(right) > 0;
    public static bool operator >=(Bytes32 left, Bytes32 right) => left.CompareTo(right) >= 0;

    public override string ToString() => "0x" + Convert.ToHexStringLower(Span);
}
