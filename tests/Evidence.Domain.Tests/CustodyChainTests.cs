using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Evidence.Domain;

namespace Evidence.Domain.Tests;

public class CustodyChainTests
{
    private static readonly DateTimeOffset Now = new(2027, 3, 1, 10, 30, 15, TimeSpan.FromHours(2));
    private static readonly Guid CaseId = Guid.NewGuid();
    private static readonly Guid ItemId = Guid.NewGuid();

    private static CustodyEvent Draft(
        CustodyAction action = CustodyAction.Registered, string actor = "ana",
        Dictionary<string, string>? details = null, Guid? itemId = null) =>
        CustodyEvent.Draft(CaseId, itemId ?? ItemId, actor, action, Now, details);

    private static List<CustodyEvent> BuildChain(int length)
    {
        var chain = new List<CustodyEvent>();
        for (var i = 0; i < length; i++)
        {
            var e = Draft(details: new() { ["step"] = i.ToString() });
            e.Chain(chain.LastOrDefault());
            chain.Add(e);
        }

        return chain;
    }

    /// <summary>Simulates what an attacker with database access does: edits a stored value directly.</summary>
    private static void Tamper(CustodyEvent e, string property, object value) =>
        typeof(CustodyEvent).GetProperty(property, BindingFlags.Public | BindingFlags.Instance)!.SetValue(e, value);

    // ---- hashing -------------------------------------------------------------------------------

    [Fact]
    public void Canonical_json_has_sorted_keys_compact_form_and_utc_microsecond_timestamp()
    {
        var e = Draft(details: new() { ["b"] = "2", ["a"] = "1" });
        e.Chain(null);

        var json = Encoding.UTF8.GetString(e.ToCanonicalBytes());

        Assert.Equal(
            $$"""{"action":"Registered","actor":"ana","caseFileId":"{{CaseId}}","details":{"a":"1","b":"2"},"evidenceItemId":"{{ItemId}}","id":"{{e.Id}}","occurredAt":"2027-03-01T08:30:15.000000Z","previousHash":"{{new string('0', 64)}}","sequence":1}""",
            json);
    }

    [Fact]
    public void Hash_is_sha256_of_the_canonical_bytes()
    {
        var e = Draft();
        e.Chain(null);

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(e.ToCanonicalBytes())), e.Hash.Value);
    }

    [Fact]
    public void Case_level_event_serialises_a_null_evidence_item()
    {
        var e = CustodyEvent.Draft(CaseId, null, "ana", CustodyAction.Sealed, Now);
        e.Chain(null);

        Assert.Contains("\"evidenceItemId\":null", Encoding.UTF8.GetString(e.ToCanonicalBytes()));
    }

    [Fact]
    public void Details_order_does_not_change_the_hash_input()
    {
        var a = Draft(details: new() { ["x"] = "1", ["y"] = "2" });
        var b = Draft(details: new() { ["y"] = "2", ["x"] = "1" });

        Assert.Equal(a.DetailsJson, b.DetailsJson);
    }

    [Fact]
    public void Strings_are_escaped_with_the_minimal_portable_rules_only()
    {
        // Escaped: quote, backslash, \n and the control character U+001F (lowercase hex).
        // Written raw as UTF-8: <, &, >, accents, non-BMP characters (emoji) and U+007F.
        var e = Draft(details: new() { ["k"] = "a\"b\\c\nd\u001f<&>ñ😀\u007f" });

        Assert.Equal("{\"k\":\"a\\\"b\\\\c\\nd\\u001f<&>ñ😀\u007f\"}", e.DetailsJson);
    }

    [Fact]
    public void Canonical_bytes_are_utf8_without_a_byte_order_mark()
    {
        var e = Draft(actor: "ñandú");
        e.Chain(null);

        var bytes = e.ToCanonicalBytes();

        Assert.Equal((byte)'{', bytes[0]);
        Assert.Contains("\"actor\":\"ñandú\"", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void Details_with_special_characters_round_trip()
    {
        var e = Draft(details: new() { ["fileName"] = "informe \"final\" ñandú <1> 😀\t.pdf" });

        Assert.Equal("informe \"final\" ñandú <1> 😀\t.pdf", e.GetDetails()["fileName"]);
    }

    [Fact]
    public void Timestamp_is_truncated_to_microseconds_so_it_survives_a_database_round_trip()
    {
        var withTicks = new DateTimeOffset(2027, 3, 1, 8, 30, 15, TimeSpan.Zero).AddTicks(1234567);
        var e = CustodyEvent.Draft(CaseId, ItemId, "ana", CustodyAction.Viewed, withTicks);

        Assert.Equal(0, e.OccurredAt.Ticks % 10);
        Assert.Equal(TimeSpan.Zero, e.OccurredAt.Offset);
    }

    // ---- chaining ------------------------------------------------------------------------------

    [Fact]
    public void First_event_starts_at_sequence_one_with_the_zero_previous_hash()
    {
        var e = Draft();
        Assert.False(e.IsChained);

        e.Chain(null);

        Assert.True(e.IsChained);
        Assert.Equal(1, e.Sequence);
        Assert.Equal(Sha256Hash.Zero, e.PreviousHash);
    }

    [Fact]
    public void Each_event_points_at_its_predecessor()
    {
        var chain = BuildChain(3);

        Assert.Equal([1L, 2L, 3L], chain.Select(e => e.Sequence));
        Assert.Equal(chain[0].Hash, chain[1].PreviousHash);
        Assert.Equal(chain[1].Hash, chain[2].PreviousHash);
        Assert.Equal(3, chain.Select(e => e.Hash).Distinct().Count());
    }

    [Fact]
    public void An_event_cannot_be_chained_twice()
    {
        var e = Draft();
        e.Chain(null);

        Assert.Throws<InvalidOperationException>(() => e.Chain(null));
    }

    [Fact]
    public void Draft_requires_an_actor() =>
        Assert.Throws<ArgumentException>(() => Draft(actor: " "));

    // ---- verification --------------------------------------------------------------------------

    [Fact]
    public void An_untouched_chain_is_valid()
    {
        var result = ChainVerifier.Verify(BuildChain(25));

        Assert.True(result.IsValid);
        Assert.Equal(25, result.EventsChecked);
        Assert.Null(result.FirstInvalidSequence);
    }

    [Fact]
    public void An_empty_chain_is_valid() => Assert.True(ChainVerifier.Verify([]).IsValid);

    [Theory]
    [InlineData(nameof(CustodyEvent.Actor), "mallory")]
    [InlineData(nameof(CustodyEvent.Action), CustodyAction.Exported)]
    [InlineData(nameof(CustodyEvent.DetailsJson), "{\"step\":\"999\"}")]
    [InlineData(nameof(CustodyEvent.DetailsJson), "{ \"step\": \"2\" }")] // same data, different bytes: still detected
    public void Tampering_with_a_field_is_detected_at_that_event(string property, object value)
    {
        var chain = BuildChain(5);
        Tamper(chain[2], property, value);

        var result = ChainVerifier.Verify(chain);

        Assert.False(result.IsValid);
        Assert.Equal(3, result.FirstInvalidSequence);
        Assert.Equal(ChainFailure.HashMismatch, result.Reason);
        Assert.Equal(2, result.EventsChecked);
    }

    [Fact]
    public void Tampering_with_the_timestamp_is_detected()
    {
        var chain = BuildChain(3);
        Tamper(chain[1], nameof(CustodyEvent.OccurredAt), Now.AddDays(-30));

        var result = ChainVerifier.Verify(chain);

        Assert.Equal(2, result.FirstInvalidSequence);
        Assert.Equal(ChainFailure.HashMismatch, result.Reason);
    }

    [Fact]
    public void Tampering_and_recomputing_the_hash_still_breaks_the_next_link()
    {
        // A smarter attacker rewrites event 3 and fixes its own hash...
        var chain = BuildChain(5);
        Tamper(chain[2], nameof(CustodyEvent.Actor), "mallory");
        Tamper(chain[2], nameof(CustodyEvent.Hash), chain[2].ComputeHash());

        var result = ChainVerifier.Verify(chain);

        // ...but event 4 still points at the old hash, so the chain breaks right after.
        Assert.False(result.IsValid);
        Assert.Equal(4, result.FirstInvalidSequence);
        Assert.Equal(ChainFailure.PreviousHashMismatch, result.Reason);
    }

    [Fact]
    public void Rewriting_the_whole_tail_is_only_stopped_by_an_external_anchor()
    {
        // Documented limit of a bare hash chain: an attacker who recomputes EVERY following hash produces
        // a self-consistent chain. Detecting this is the job of the Merkle roots anchored on-chain (phase 4).
        var original = BuildChain(4);
        var anchoredLastHash = original[3].Hash;

        var forged = new List<CustodyEvent>();
        for (var i = 0; i < 4; i++)
        {
            var e = Draft(actor: i == 1 ? "mallory" : "ana", details: new() { ["step"] = i.ToString() });
            e.Chain(forged.LastOrDefault());
            forged.Add(e);
        }

        Assert.True(ChainVerifier.Verify(forged).IsValid);
        Assert.NotEqual(anchoredLastHash, forged[3].Hash);
    }

    [Fact]
    public void A_deleted_event_is_detected_as_a_sequence_gap()
    {
        var chain = BuildChain(5);
        chain.RemoveAt(2);

        var result = ChainVerifier.Verify(chain);

        Assert.Equal(4, result.FirstInvalidSequence);
        Assert.Equal(ChainFailure.SequenceGap, result.Reason);
    }

    [Fact]
    public void Removing_the_first_event_is_detected()
    {
        var chain = BuildChain(3);
        chain.RemoveAt(0);

        Assert.Equal(ChainFailure.SequenceGap, ChainVerifier.Verify(chain).Reason);
    }

    [Fact]
    public void Reordered_events_are_detected()
    {
        var chain = BuildChain(4);
        (chain[1], chain[2]) = (chain[2], chain[1]);

        var result = ChainVerifier.Verify(chain);

        Assert.False(result.IsValid);
        Assert.Equal(3, result.FirstInvalidSequence);
    }

    [Fact]
    public void A_swapped_previous_hash_is_detected()
    {
        var chain = BuildChain(4);
        Tamper(chain[2], nameof(CustodyEvent.PreviousHash), chain[0].Hash);

        var result = ChainVerifier.Verify(chain);

        Assert.Equal(3, result.FirstInvalidSequence);
        Assert.Equal(ChainFailure.PreviousHashMismatch, result.Reason);
    }

    [Fact]
    public void Verification_can_resume_from_a_trusted_event_in_batches()
    {
        var chain = BuildChain(6);
        var verifier = ChainVerifier.StartingAfter(chain[2].Sequence, chain[2].Hash);

        foreach (var e in chain.Skip(3))
        {
            Assert.True(verifier.Accept(e));
        }

        Assert.True(verifier.Result.IsValid);
        Assert.Equal(3, verifier.Result.EventsChecked);
    }

    [Fact]
    public void The_verifier_stops_accepting_after_the_first_failure()
    {
        var chain = BuildChain(4);
        Tamper(chain[1], nameof(CustodyEvent.Actor), "mallory");
        var verifier = new ChainVerifier();

        Assert.True(verifier.Accept(chain[0]));
        Assert.False(verifier.Accept(chain[1]));
        Assert.False(verifier.Accept(chain[2]));
        Assert.Equal(2, verifier.Result.FirstInvalidSequence);
    }
}
