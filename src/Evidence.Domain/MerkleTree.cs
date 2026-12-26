namespace Evidence.Domain;

/// <summary>
/// Merkle tree byte-compatible with OpenZeppelin's <c>MerkleProof</c> (and therefore with
/// <c>EvidenceAnchor.verify</c>): leaves are <c>keccak256(keccak256(abi.encode(eventHash)))</c>, parents are
/// <c>keccak256(min(a,b) ‖ max(a,b))</c> and an odd node is promoted unchanged to the next level.
/// </summary>
public sealed class MerkleTree
{
    private readonly List<Bytes32[]> _levels = [];

    public MerkleTree(IEnumerable<Bytes32> leaves)
    {
        var level = leaves.ToArray();
        if (level.Length == 0)
        {
            throw new ArgumentException("A Merkle tree needs at least one leaf.", nameof(leaves));
        }

        _levels.Add(level);
        while (level.Length > 1)
        {
            level = NextLevel(level);
            _levels.Add(level);
        }
    }

    public int LeafCount => _levels[0].Length;

    public Bytes32 Root => _levels[^1][0];

    /// <summary>
    /// The leaf of a custody event: the SHA-256 event hash, abi-encoded (it is already 32 bytes) and hashed twice
    /// so a 64-byte internal node can never be mistaken for a leaf (second-preimage protection).
    /// </summary>
    public static Bytes32 LeafOf(Sha256Hash eventHash) => LeafOf(Bytes32.FromSha256(eventHash));

    public static Bytes32 LeafOf(Bytes32 eventHash) =>
        Bytes32.FromBytes(Keccak256.Hash(Keccak256.Hash(eventHash.Span)));

    /// <summary>Sibling hashes from the leaf at <paramref name="index"/> up to the root (empty for a single-leaf tree).</summary>
    public IReadOnlyList<Bytes32> GetProof(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, LeafCount);

        var proof = new List<Bytes32>();
        for (var depth = 0; depth < _levels.Count - 1; depth++)
        {
            var sibling = index ^ 1;
            if (sibling < _levels[depth].Length)
            {
                proof.Add(_levels[depth][sibling]);
            }

            index /= 2;
        }

        return proof;
    }

    public static bool Verify(Bytes32 root, Bytes32 leaf, IEnumerable<Bytes32> proof)
    {
        var computed = leaf;
        foreach (var sibling in proof)
        {
            computed = HashPair(computed, sibling);
        }

        return computed == root;
    }

    private static Bytes32[] NextLevel(Bytes32[] level)
    {
        var next = new Bytes32[(level.Length + 1) / 2];
        for (var i = 0; i < next.Length; i++)
        {
            next[i] = (2 * i) + 1 < level.Length ? HashPair(level[2 * i], level[(2 * i) + 1]) : level[2 * i];
        }

        return next;
    }

    private static Bytes32 HashPair(Bytes32 a, Bytes32 b)
    {
        var (low, high) = a.CompareTo(b) <= 0 ? (a, b) : (b, a);
        Span<byte> buffer = stackalloc byte[Bytes32.Length * 2];
        low.Span.CopyTo(buffer);
        high.Span.CopyTo(buffer[Bytes32.Length..]);
        return Bytes32.FromBytes(Keccak256.Hash(buffer));
    }
}
