using System.Net;
using System.Net.Http.Json;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Evidence.Api.Endpoints;
using Evidence.Application;
using Evidence.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Nethereum.ABI.FunctionEncoding.Attributes;
using Nethereum.Contracts;
using Nethereum.Web3;
using Npgsql;

namespace Evidence.Api.IntegrationTests;

/// <summary>
/// Phase 4 end to end, on a real local EVM node (Anvil): the worker's service anchors custody events, the
/// public verification endpoints prove them against the contract, and every kind of tampering is caught.
/// </summary>
public sealed class AnchoringTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly HttpClient _client = factory.As(TestUsers.Investigator);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    // The contract's own `verify`, called straight from the test: this is what a third party would do.
    [Function("verify", "bool")]
    private sealed class VerifyFunction : FunctionMessage
    {
        [Parameter("uint256", "batchId", 1)] public BigInteger BatchId { get; set; }
        [Parameter("bytes32", "leaf", 2)] public byte[] Leaf { get; set; } = [];
        [Parameter("bytes32[]", "proof", 3)] public List<byte[]> Proof { get; set; } = [];
    }

    private async Task<bool> ContractAcceptsAsync(MerkleProofReport proof)
    {
        var web3 = new Web3(factory.AnvilRpcUrl);
        return await web3.Eth.GetContractQueryHandler<VerifyFunction>().QueryAsync<bool>(
            proof.ContractAddress,
            new VerifyFunction
            {
                BatchId = proof.BatchId,
                Leaf = Bytes32.Parse(proof.Leaf).Span.ToArray(),
                Proof = proof.Proof.Select(p => Bytes32.Parse(p).Span.ToArray()).ToList(),
            });
    }

    private async Task<VerificationReport> VerifyAsync(Guid evidenceId)
    {
        var response = await _client.GetAsync($"/api/verify/evidence/{evidenceId}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<VerificationReport>(Json, Ct))!;
    }

    private async Task<(Guid CaseId, EvidenceItemResponse Item)> SeedAsync(int extraReads = 2, byte[]? content = null)
    {
        var caseFile = await _client.CreateCaseFileAsync();
        var item = await _client.UploadOkAsync(caseFile.Id, content ?? RandomNumberGenerator.GetBytes(512));
        for (var i = 0; i < extraReads; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/api/evidence/{item.Id}/content", Ct)).StatusCode);
        }

        return (caseFile.Id, item);
    }

    private async Task AnchorAsync()
    {
        var run = await factory.AnchorAllAsync(Ct);
        Assert.Equal(0, run.Failures);
    }

    // ------------------------------------------------------------------ happy path

    [Fact]
    public async Task Events_not_yet_anchored_report_NotYetAnchored_but_nothing_is_wrong()
    {
        var (_, item) = await SeedAsync();

        var report = await VerifyAsync(item.Id);

        Assert.Equal(VerificationStatus.NotYetAnchored, report.Status);
        Assert.True(report.File.Matches);
        Assert.True(report.Chain.IsValid);
        Assert.All(report.Events, e => Assert.Equal(EventAnchorState.NotYetAnchored, e.State));
    }

    [Fact]
    public async Task Anchored_evidence_is_Verified_and_every_proof_is_accepted_by_the_contract()
    {
        var (_, item) = await SeedAsync(extraReads: 4);
        await AnchorAsync();

        var report = await VerifyAsync(item.Id);

        Assert.Equal(VerificationStatus.Verified, report.Status);
        Assert.Equal(5, report.Events.Count); // Registered + 4 Downloaded
        foreach (var e in report.Events)
        {
            Assert.Equal(EventAnchorState.Anchored, e.State);
            var proof = e.Merkle!;
            Assert.True(proof.Valid);
            Assert.Equal(proof.ComputedRoot, proof.OnChainRoot);
            Assert.StartsWith("0x", proof.TxHash, StringComparison.Ordinal);
            Assert.True(proof.BlockNumber > 0);
            // The contract (not our code) accepts the proof built in C#: byte-for-byte compatibility.
            Assert.True(await ContractAcceptsAsync(proof), $"contract rejected the proof of event {e.Sequence}");
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(8)]
    public async Task C_sharp_proofs_verify_on_the_deployed_contract_for_any_batch_size(int downloads)
    {
        await AnchorAsync(); // flush whatever other tests left, so this batch is exactly ours
        var (_, item) = await SeedAsync(extraReads: downloads - 1);
        await AnchorAsync();

        var report = await VerifyAsync(item.Id);

        Assert.Equal(VerificationStatus.Verified, report.Status);
        Assert.Equal(downloads, report.Events.Count);
        foreach (var e in report.Events)
        {
            Assert.True(await ContractAcceptsAsync(e.Merkle!));
        }

        // A proof for a different leaf must be rejected by the contract.
        var first = report.Events[0].Merkle!;
        var forged = first with { Leaf = MerkleTree.LeafOf(Bytes32.Zero).ToString() };
        Assert.False(await ContractAcceptsAsync(forged));
    }

    [Fact]
    public async Task Anchoring_is_idempotent_when_nothing_new_happened()
    {
        await SeedAsync();
        await AnchorAsync();
        var second = await factory.AnchorAllAsync(Ct);

        Assert.Equal(0, second.BatchesCreated);
        Assert.Equal(0, second.BatchesSubmitted);
    }

    [Fact]
    public async Task Batches_are_contiguous_and_cover_the_chain_without_overlap()
    {
        await SeedAsync();
        await AnchorAsync();
        await SeedAsync();
        await AnchorAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var batches = scope.ServiceProvider.GetRequiredService<IAnchorBatches>();
        var stats = await batches.GetStatsAsync(Ct);
        Assert.Equal(stats.LatestSequence, stats.LastConfirmedSequence);

        long expectedNext = 1;
        for (var seq = 1L; seq <= stats.LatestSequence; seq += 1)
        {
            var batch = await batches.FindCoveringAsync(seq, Ct);
            Assert.NotNull(batch);
            Assert.Equal(AnchorStatus.Confirmed, batch.Status);
            if (seq == batch.FromSequence)
            {
                Assert.Equal(expectedNext, batch.FromSequence);
                expectedNext = batch.ToSequence + 1;
            }
        }
    }

    // ------------------------------------------------------------------ crash recovery

    [Fact]
    public async Task A_crash_after_the_transaction_was_sent_is_recovered_without_resending()
    {
        await AnchorAsync(); // start from a clean slate
        await SeedAsync();
        await factory.Services.GetRequiredService<IAnchorRegistry>().EnsureContractAsync(Ct);

        // Simulate the worker dying right after the node accepted the transaction: the batch exists as
        // Pending in the database, the root is on-chain, but the transaction hash was never saved.
        string sentTx;
        long batchId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var registry = scope.ServiceProvider.GetRequiredService<IAnchorRegistry>();
            var batches = scope.ServiceProvider.GetRequiredService<IAnchorBatches>();
            var target = await registry.GetTargetAsync(Ct);
            var batch = await batches.CreateNextAsync(
                new AnchoringOptions { MaxBatchAge = TimeSpan.Zero }, target, DateTimeOffset.UtcNow, Ct);
            Assert.NotNull(batch);
            Assert.Equal(AnchorStatus.Pending, batch.Status);
            sentTx = await registry.SubmitAsync(batch, Ct);
            batchId = batch.Id;
        }

        var run = await factory.AnchorAllAsync(Ct);

        Assert.Equal(0, run.Failures);
        Assert.Equal(0, run.BatchesCreated); // the batch already existed: it is resumed, not recreated
        Assert.Equal(1, run.BatchesSubmitted); // "submitted" = resumed from the on-chain log
        Assert.Equal(1, run.BatchesConfirmed);

        await using var verify = factory.Services.CreateAsyncScope();
        var outbox = verify.ServiceProvider.GetRequiredService<IAnchorBatches>();
        var stats = await outbox.GetStatsAsync(Ct);
        var recovered = (await outbox.FindCoveringAsync(stats.LatestSequence, Ct))!;
        Assert.Equal(batchId, recovered.Id);
        Assert.Equal(AnchorStatus.Confirmed, recovered.Status);
        Assert.Equal(sentTx, recovered.TxHash); // the original transaction: nothing was sent twice
        Assert.Empty(await outbox.GetOpenAsync(Ct));
    }

    // ------------------------------------------------------------------ tampering

    [Fact]
    public async Task Replacing_the_stored_file_is_reported_as_Tampered()
    {
        var (caseId, item) = await SeedAsync();
        await AnchorAsync();
        Assert.Equal(VerificationStatus.Verified, (await VerifyAsync(item.Id)).Status);

        var blob = factory.Blobs.GetBlobContainerClient(ContainerNaming.For(caseId)).GetBlobClient(item.Sha256);
        await blob.UploadAsync(BinaryData.FromString("swapped evidence"), overwrite: true, Ct);

        var report = await VerifyAsync(item.Id);

        Assert.Equal(VerificationStatus.Tampered, report.Status);
        Assert.False(report.File.Matches);
        Assert.NotEqual(report.File.StoredSha256, report.File.RecomputedSha256);
        Assert.True(report.Chain.IsValid); // the log itself is untouched; only the file changed
        Assert.Contains("no longer matches", report.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Editing_an_anchored_event_is_reported_as_Tampered_by_the_chain_and_the_merkle_root()
    {
        var (_, item) = await SeedAsync();
        await AnchorAsync();
        var victim = (await _client.GetCustodyAsync(item.Id))[1].Sequence;

        await WithTriggersOffAsync(async c =>
        {
            await ExecuteAsync(c, $"UPDATE custody_events SET \"Actor\" = 'mallory' WHERE \"Sequence\" = {victim}");

            var report = await VerifyAsync(item.Id);

            Assert.Equal(VerificationStatus.Tampered, report.Status);
            Assert.False(report.Chain.IsValid);
            Assert.Equal(victim, report.Chain.FirstInvalidSequence);
            var edited = report.Events.Single(e => e.Sequence == victim);
            Assert.Equal(EventAnchorState.Tampered, edited.State);

            await ExecuteAsync(c, $"UPDATE custody_events SET \"Actor\" = 'investigator' WHERE \"Sequence\" = {victim}");
        });

        Assert.Equal(VerificationStatus.Verified, (await VerifyAsync(item.Id)).Status);
    }

    [Fact]
    public async Task Rewriting_the_whole_tail_with_recomputed_hashes_is_caught_by_the_on_chain_root()
    {
        // The hash chain alone cannot see this attack (docs/custody-log.md): the attacker edits an event and
        // recomputes every hash after it, so the chain is self-consistent again. The anchored root is not.
        await AnchorAsync();
        var (_, item) = await SeedAsync(extraReads: 2);
        await AnchorAsync();
        var events = await _client.GetCustodyAsync(item.Id);
        var firstSequence = events[0].Sequence;

        var saved = new List<(long Sequence, string Actor, string Hash, string PreviousHash)>();
        await WithTriggersOffAsync(async c =>
        {
            // Rewrite from the victim to the end of the whole chain.
            await using (var read = new NpgsqlCommand(
                "SELECT \"Sequence\", \"Actor\", \"Hash\", \"PreviousHash\" FROM custody_events WHERE \"Sequence\" >= @s ORDER BY 1", c))
            {
                read.Parameters.AddWithValue("s", firstSequence);
                await using var reader = await read.ExecuteReaderAsync(Ct);
                while (await reader.ReadAsync(Ct))
                {
                    saved.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
                }
            }

            var forged = await RewriteTailAsync(c, firstSequence);
            Assert.True(forged, "the attack setup should succeed");

            Assert.True((await _client.VerifyChainAsync()).IsValid, "the forged chain is internally consistent");
            var report = await VerifyAsync(item.Id);
            Assert.Equal(VerificationStatus.Tampered, report.Status);
            Assert.True(report.Chain.IsValid);
            Assert.Contains(report.Events, e => e.State == EventAnchorState.Tampered);

            foreach (var row in saved)
            {
                await ExecuteAsync(c,
                    $"UPDATE custody_events SET \"Actor\" = '{row.Actor}', \"Hash\" = '{row.Hash}', \"PreviousHash\" = '{row.PreviousHash}' WHERE \"Sequence\" = {row.Sequence}");
            }
        });

        Assert.Equal(VerificationStatus.Verified, (await VerifyAsync(item.Id)).Status);
    }

    /// <summary>Changes the actor of <paramref name="from"/> and recomputes the hash chain to the end.</summary>
    private static async Task<bool> RewriteTailAsync(NpgsqlConnection c, long from)
    {
        var rows = new List<CustodyEvent>();
        await using (var read = new NpgsqlCommand(
            "SELECT \"Sequence\", \"Id\", \"CaseFileId\", \"EvidenceItemId\", \"Actor\", \"Action\", \"OccurredAt\", \"DetailsJson\" "
            + "FROM custody_events WHERE \"Sequence\" >= @s ORDER BY 1", c))
        {
            read.Parameters.AddWithValue("s", from);
            await using var reader = await read.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                rows.Add(CustodyEventReflection.Rehydrate(
                    reader.GetInt64(0), reader.GetGuid(1), reader.GetGuid(2),
                    reader.IsDBNull(3) ? null : reader.GetGuid(3), reader.GetString(4),
                    Enum.Parse<CustodyAction>(reader.GetString(5)), reader.GetFieldValue<DateTimeOffset>(6), reader.GetString(7)));
            }
        }

        await using var prevCmd = new NpgsqlCommand("SELECT \"Hash\" FROM custody_events WHERE \"Sequence\" = @p", c);
        prevCmd.Parameters.AddWithValue("p", from - 1);
        var previous = from == 1 ? Sha256Hash.Zero.Value : (string?)await prevCmd.ExecuteScalarAsync(Ct) ?? Sha256Hash.Zero.Value;

        var previousHash = Sha256Hash.Parse(previous);
        for (var i = 0; i < rows.Count; i++)
        {
            var forged = CustodyEventReflection.Forge(rows[i], i == 0 ? "mallory" : rows[i].Actor, previousHash);
            await ExecuteAsync(c,
                $"UPDATE custody_events SET \"Actor\" = '{forged.Actor}', \"PreviousHash\" = '{forged.PreviousHash}', \"Hash\" = '{forged.Hash}' WHERE \"Sequence\" = {forged.Sequence}");
            previousHash = forged.Hash;
        }

        return true;
    }

    [Fact]
    public async Task Deleting_the_latest_events_is_caught_because_the_batch_no_longer_matches_the_root()
    {
        // A bare hash chain cannot detect truncation; the anchored Merkle root can.
        await AnchorAsync();
        var (_, item) = await SeedAsync(extraReads: 1);
        await AnchorAsync();
        var events = await _client.GetCustodyAsync(item.Id);
        var last = events[^1].Sequence;

        string? backup = null;
        await WithTriggersOffAsync(async c =>
        {
            await using (var read = new NpgsqlCommand($"SELECT row_to_json(e)::text FROM custody_events e WHERE \"Sequence\" = {last}", c))
            {
                backup = (string?)await read.ExecuteScalarAsync(Ct);
            }

            await ExecuteAsync(c, $"DELETE FROM custody_events WHERE \"Sequence\" = {last}");

            Assert.True((await _client.VerifyChainAsync()).IsValid, "a truncated chain still looks valid");
            var report = await VerifyAsync(item.Id);
            Assert.Equal(VerificationStatus.Tampered, report.Status);
            Assert.Contains(report.Events, e => e.State == EventAnchorState.Tampered);

            await using var restore = new NpgsqlCommand(
                "INSERT INTO custody_events SELECT * FROM json_populate_record(NULL::custody_events, @row::json)", c);
            restore.Parameters.AddWithValue("row", backup!);
            await restore.ExecuteNonQueryAsync(Ct);
        });

        Assert.Equal(VerificationStatus.Verified, (await VerifyAsync(item.Id)).Status);
    }

    // ------------------------------------------------------------------ file verification

    [Fact]
    public async Task A_registered_file_is_found_by_its_content_and_verified()
    {
        var content = RandomNumberGenerator.GetBytes(2048);
        var (_, item) = await SeedAsync(content: content);
        await AnchorAsync();

        var report = await PostFileAsync(content);

        Assert.True(report.Registered);
        Assert.Equal(item.Sha256, report.Sha256);
        Assert.Equal(VerificationStatus.Verified, report.Status);
        Assert.Equal(item.Id, Assert.Single(report.Matches).EvidenceItemId);
    }

    [Fact]
    public async Task A_file_that_is_not_registered_is_reported_as_such()
    {
        var report = await PostFileAsync(RandomNumberGenerator.GetBytes(300));

        Assert.False(report.Registered);
        Assert.Null(report.Status);
        Assert.Empty(report.Matches);
    }

    [Fact]
    public async Task A_one_byte_difference_makes_the_file_unregistered()
    {
        var content = RandomNumberGenerator.GetBytes(1024);
        await SeedAsync(content: content);
        await AnchorAsync();

        var altered = (byte[])content.Clone();
        altered[500] ^= 0x01;

        Assert.False((await PostFileAsync(altered)).Registered);
    }

    [Fact]
    public async Task Verify_file_without_a_file_part_is_a_bad_request()
    {
        var response = await _client.PostAsync("/api/verify/file", new MultipartFormDataContent { { new StringContent("x"), "note" } }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<FileVerificationReport> PostFileAsync(byte[] content)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(content), "file", "evidence.bin" } };
        var response = await _client.PostAsync("/api/verify/file", form, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<FileVerificationReport>(Json, Ct))!;
    }

    // ------------------------------------------------------------------ errors

    [Fact]
    public async Task Verifying_an_unknown_item_is_a_404_problem()
    {
        var response = await _client.GetAsync($"/api/verify/evidence/{Guid.NewGuid()}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task When_the_blockchain_node_is_unreachable_verification_is_a_503_not_a_false_Verified()
    {
        var (_, item) = await SeedAsync();
        await AnchorAsync();

        using var offline = factory.WithWebHostBuilder(b => b.UseSetting("Blockchain:RpcUrl", "http://127.0.0.1:1"));
        var response = await offline.CreateClient().GetAsync($"/api/verify/evidence/{item.Id}", Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Unanchored_items_can_still_be_verified_without_a_blockchain()
    {
        // Nothing needs the node until a batch is Confirmed: NotYetAnchored must not depend on connectivity.
        var (_, item) = await SeedAsync();

        using var offline = factory.WithWebHostBuilder(b => b.UseSetting("Blockchain:RpcUrl", "http://127.0.0.1:1"));
        var response = await offline.CreateClient().GetAsync($"/api/verify/evidence/{item.Id}", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = (await response.Content.ReadFromJsonAsync<VerificationReport>(Json, Ct))!;
        Assert.Equal(VerificationStatus.NotYetAnchored, report.Status);
    }

    // ------------------------------------------------------------------ plumbing

    private async Task WithTriggersOffAsync(Func<NpgsqlConnection, Task> tamper)
    {
        await using var connection = new NpgsqlConnection(factory.PostgresConnectionString);
        await connection.OpenAsync(Ct);
        await ExecuteAsync(connection, "ALTER TABLE custody_events DISABLE TRIGGER custody_events_no_update_delete");
        try
        {
            await tamper(connection);
        }
        finally
        {
            await ExecuteAsync(connection, "ALTER TABLE custody_events ENABLE TRIGGER custody_events_no_update_delete");
        }
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
