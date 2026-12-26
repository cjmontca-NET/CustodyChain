namespace Evidence.Domain;

/// <summary>
/// Keccak-256 as used by Ethereum (original Keccak padding <c>0x01</c>, NOT the NIST SHA3-256 <c>0x06</c>).
/// .NET ships SHA-3 only, so the 40 lines of the permutation live here to keep the domain free of
/// third-party packages. Verified against published test vectors and cross-checked with Nethereum in tests.
/// </summary>
public static class Keccak256
{
    private const int RateBytes = 136; // (1600 - 2 * 256) / 8
    public const int DigestBytes = 32;

    private static readonly ulong[] RoundConstants =
    [
        0x0000000000000001UL, 0x0000000000008082UL, 0x800000000000808AUL, 0x8000000080008000UL,
        0x000000000000808BUL, 0x0000000080000001UL, 0x8000000080008081UL, 0x8000000000008009UL,
        0x000000000000008AUL, 0x0000000000000088UL, 0x0000000080008009UL, 0x000000008000000AUL,
        0x000000008000808BUL, 0x800000000000008BUL, 0x8000000000008089UL, 0x8000000000008003UL,
        0x8000000000008002UL, 0x8000000000000080UL, 0x000000000000800AUL, 0x800000008000000AUL,
        0x8000000080008081UL, 0x8000000000008080UL, 0x0000000080000001UL, 0x8000000080008008UL,
    ];

    // Rotation offsets and lane order of the combined rho + pi step.
    private static readonly int[] Rotations =
        [1, 3, 6, 10, 15, 21, 28, 36, 45, 55, 2, 14, 27, 41, 56, 8, 25, 43, 62, 18, 39, 61, 20, 44];

    private static readonly int[] PiLanes =
        [10, 7, 11, 17, 18, 3, 5, 16, 8, 21, 24, 4, 15, 23, 19, 13, 12, 2, 20, 14, 22, 9, 6, 1];

    public static byte[] Hash(ReadOnlySpan<byte> data)
    {
        var state = new ulong[25];
        var offset = 0;

        while (data.Length - offset >= RateBytes)
        {
            Absorb(state, data.Slice(offset, RateBytes));
            offset += RateBytes;
        }

        var block = new byte[RateBytes];
        data[offset..].CopyTo(block);
        block[data.Length - offset] ^= 0x01;
        block[RateBytes - 1] ^= 0x80;
        Absorb(state, block);

        var digest = new byte[DigestBytes];
        for (var i = 0; i < DigestBytes; i++)
        {
            digest[i] = (byte)(state[i / 8] >> (8 * (i % 8)));
        }

        return digest;
    }

    private static void Absorb(ulong[] state, ReadOnlySpan<byte> block)
    {
        for (var i = 0; i < RateBytes / 8; i++)
        {
            state[i] ^= BitConverter.ToUInt64(block.Slice(i * 8, 8)); // little-endian lanes (x86/ARM)
        }

        Permute(state);
    }

    private static void Permute(ulong[] a)
    {
        Span<ulong> c = stackalloc ulong[5];
        for (var round = 0; round < 24; round++)
        {
            // theta
            for (var x = 0; x < 5; x++)
            {
                c[x] = a[x] ^ a[x + 5] ^ a[x + 10] ^ a[x + 15] ^ a[x + 20];
            }

            for (var x = 0; x < 5; x++)
            {
                var d = c[(x + 4) % 5] ^ ulong.RotateLeft(c[(x + 1) % 5], 1);
                for (var y = 0; y < 25; y += 5)
                {
                    a[y + x] ^= d;
                }
            }

            // rho + pi
            var current = a[1];
            for (var i = 0; i < 24; i++)
            {
                var target = PiLanes[i];
                var next = a[target];
                a[target] = ulong.RotateLeft(current, Rotations[i]);
                current = next;
            }

            // chi
            for (var y = 0; y < 25; y += 5)
            {
                for (var x = 0; x < 5; x++)
                {
                    c[x] = a[y + x];
                }

                for (var x = 0; x < 5; x++)
                {
                    a[y + x] = c[x] ^ (~c[(x + 1) % 5] & c[(x + 2) % 5]);
                }
            }

            // iota
            a[0] ^= RoundConstants[round];
        }
    }
}
