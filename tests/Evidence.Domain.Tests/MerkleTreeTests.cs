using System.Text;
using Evidence.Domain;

namespace Evidence.Domain.Tests;

public class Keccak256Tests
{
    [Theory]
    [InlineData("", "c5d2460186f7233c927e7db2dcc703c0e500b653ca82273b7bfad8045d85a470")]
    [InlineData("abc", "4e03657aea45a94fc7d47ba826c8d667c0d1e6e33a64a036ec44f58fa12d6c45")]
    [InlineData("The quick brown fox jumps over the lazy dog", "4d741b6f1eb29cb2a9b9911c82f56fa8d73b04959d3d9d222895df6c0b28aa15")]
    public void Matches_published_vectors(string input, string expected) =>
        Assert.Equal(expected, Convert.ToHexStringLower(Keccak256.Hash(Encoding.UTF8.GetBytes(input))));

    // Lengths around the 136-byte rate boundary exercise the padding; expected values come from `cast keccak`.
    [Theory]
    [InlineData(135, "34367dc248bbd832f4e3e69dfaac2f92638bd0bbd18f2912ba4ef454919cf446")]
    [InlineData(136, "a6c4d403279fe3e0af03729caada8374b5ca54d8065329a3ebcaeb4b60aa386e")]
    [InlineData(137, "d869f639c7046b4929fc92a4d988a8b22c55fbadb802c0c66ebcd484f1915f39")]
    [InlineData(300, "5b7e0e47a96f32a88b4f14ca177982790807c40e1a105742ba0fc1babe1ef826")]
    public void Handles_block_boundaries(int length, string expected) =>
        Assert.Equal(expected, Convert.ToHexStringLower(Keccak256.Hash(Encoding.ASCII.GetBytes(new string('a', length)))));
}

public class Bytes32Tests
{
    [Fact]
    public void Parses_and_formats_round_trip()
    {
        var text = "0xb5d9d894133a730aa651ef62d26b0ffa846233c74177a591a4a896adfda97d22";
        Assert.Equal(text, Bytes32.Parse(text.ToUpperInvariant().Replace("0X", "0x", StringComparison.Ordinal)).ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0x1234")]
    [InlineData("b5d9d894133a730aa651ef62d26b0ffa846233c74177a591a4a896adfda97d22")]
    [InlineData("0xz5d9d894133a730aa651ef62d26b0ffa846233c74177a591a4a896adfda97d22")]
    public void Rejects_malformed_input(string? text) => Assert.False(Bytes32.TryParse(text, out _));

    [Fact]
    public void Default_value_behaves_as_zero()
    {
        Bytes32 value = default;
        Assert.True(value.IsZero);
        Assert.Equal(Bytes32.Zero, value);
    }

    [Fact]
    public void Compares_as_big_endian_numbers()
    {
        var low = Bytes32.Parse("0x" + new string('0', 63) + "1");
        var high = Bytes32.Parse("0x1" + new string('0', 63));
        Assert.True(low < high);
        Assert.True(high > low);
        Assert.Equal(0, low.CompareTo(low));
    }
}

public class MerkleTreeTests
{
    // Golden vector shared with contracts/test/EvidenceAnchor.t.sol (test_LeafOf_KnownVector).
    [Fact]
    public void Leaf_matches_the_solidity_golden_vector()
    {
        var eventHash = Sha256Hash.Parse(new string('0', 63) + "1");
        Assert.Equal(
            "0xb5d9d894133a730aa651ef62d26b0ffa846233c74177a591a4a896adfda97d22",
            MerkleTree.LeafOf(eventHash).ToString());
    }

    private static List<Bytes32> Leaves(int count) =>
        Enumerable.Range(0, count)
            .Select(i => MerkleTree.LeafOf(Bytes32.FromBytes(Keccak256.Hash(BitConverter.GetBytes(i)))))
            .ToList();

    [Fact]
    public void Single_leaf_tree_has_the_leaf_as_root_and_an_empty_proof()
    {
        var leaves = Leaves(1);
        var tree = new MerkleTree(leaves);
        Assert.Equal(leaves[0], tree.Root);
        Assert.Empty(tree.GetProof(0));
        Assert.True(MerkleTree.Verify(tree.Root, leaves[0], []));
    }

    [Fact]
    public void Two_leaf_root_is_the_sorted_pair_hash()
    {
        var leaves = Leaves(2);
        var (low, high) = leaves[0] < leaves[1] ? (leaves[0], leaves[1]) : (leaves[1], leaves[0]);
        var expected = Bytes32.FromBytes(Keccak256.Hash([.. low.Span, .. high.Span]));
        Assert.Equal(expected, new MerkleTree(leaves).Root);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(33)]
    [InlineData(100)]
    public void Every_leaf_has_a_valid_proof(int count)
    {
        var leaves = Leaves(count);
        var tree = new MerkleTree(leaves);

        for (var i = 0; i < count; i++)
        {
            Assert.True(MerkleTree.Verify(tree.Root, leaves[i], tree.GetProof(i)), $"leaf {i} of {count}");
        }
    }

    [Fact]
    public void Proof_is_rejected_for_a_different_leaf_or_a_tampered_sibling()
    {
        var leaves = Leaves(6);
        var tree = new MerkleTree(leaves);
        var proof = tree.GetProof(2).ToList();

        Assert.False(MerkleTree.Verify(tree.Root, leaves[3], proof));
        Assert.False(MerkleTree.Verify(tree.Root, MerkleTree.LeafOf(Bytes32.Zero), proof));

        proof[0] = Bytes32.Zero;
        Assert.False(MerkleTree.Verify(tree.Root, leaves[2], proof));
    }

    [Fact]
    public void Changing_any_leaf_changes_the_root()
    {
        var leaves = Leaves(5);
        var original = new MerkleTree(leaves).Root;
        leaves[4] = MerkleTree.LeafOf(Bytes32.Zero);
        Assert.NotEqual(original, new MerkleTree(leaves).Root);
    }

    [Fact]
    public void Rejects_empty_input_and_out_of_range_index()
    {
        Assert.Throws<ArgumentException>(() => new MerkleTree([]));
        var tree = new MerkleTree(Leaves(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.GetProof(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => tree.GetProof(-1));
    }
}

public class AnchorBatchTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Contract = "0x5FbDB2315678afecb367f032d93F642f64180aa3";

    internal static List<CustodyEvent> Events(int count)
    {
        var list = new List<CustodyEvent>();
        CustodyEvent? previous = null;
        for (var i = 0; i < count; i++)
        {
            var e = CustodyEvent.Draft(Guid.NewGuid(), null, "ana", CustodyAction.Registered, Now.AddSeconds(i));
            e.Chain(previous);
            previous = e;
            list.Add(e);
        }

        return list;
    }

    [Fact]
    public void Create_covers_the_range_and_computes_the_root_from_event_hashes()
    {
        var events = Events(5);
        var batch = AnchorBatch.Create(1, events, 31337, Contract, Now);

        Assert.Equal(1, batch.FromSequence);
        Assert.Equal(5, batch.ToSequence);
        Assert.Equal(5, batch.EventCount);
        Assert.Equal(AnchorStatus.Pending, batch.Status);
        Assert.Equal(Contract.ToLowerInvariant(), batch.ContractAddress);
        Assert.Equal(AnchorBatch.BuildTree(events).Root, batch.MerkleRoot);
        Assert.True(batch.Covers(3));
        Assert.False(batch.Covers(6));
    }

    [Fact]
    public void Create_rejects_empty_or_non_consecutive_events()
    {
        Assert.Throws<ArgumentException>(() => AnchorBatch.Create(1, [], 1, Contract, Now));
        var events = Events(3);
        events.RemoveAt(1);
        Assert.Throws<ArgumentException>(() => AnchorBatch.Create(1, events, 1, Contract, Now));
    }

    [Fact]
    public void Happy_path_pending_submitted_confirmed()
    {
        var batch = AnchorBatch.Create(1, Events(2), 1, Contract, Now);
        batch.MarkSubmitted("0xabc", Now);
        Assert.Equal(AnchorStatus.Submitted, batch.Status);
        Assert.Equal(1, batch.Attempts);

        batch.MarkConfirmed("0xabc", 42, Now.AddSeconds(3));
        Assert.Equal(AnchorStatus.Confirmed, batch.Status);
        Assert.Equal(42, batch.BlockNumber);
        Assert.Equal(Now.AddSeconds(3), batch.ConfirmedAt);
        Assert.False(batch.IsOpen);
    }

    [Fact]
    public void Failure_keeps_the_batch_open_and_records_the_error()
    {
        var batch = AnchorBatch.Create(1, Events(2), 1, Contract, Now);
        batch.MarkFailed(new string('x', 5000));
        Assert.Equal(AnchorStatus.Failed, batch.Status);
        Assert.Equal(1000, batch.LastError!.Length);
        Assert.True(batch.IsOpen);

        batch.ResetToPending("tx dropped");
        Assert.Equal(AnchorStatus.Pending, batch.Status);
        Assert.Null(batch.TxHash);
    }

    [Fact]
    public void A_confirmed_batch_is_final()
    {
        var batch = AnchorBatch.Create(1, Events(1), 1, Contract, Now);
        batch.MarkConfirmed("0xabc", 1, Now);
        Assert.Throws<InvalidOperationException>(() => batch.MarkFailed("late"));
        Assert.Throws<InvalidOperationException>(() => batch.MarkSubmitted("0xdef", Now));
        Assert.Throws<InvalidOperationException>(() => batch.ResetToPending("x"));
    }
}
