using System.Security.Cryptography;
using Evidence.Domain;
using Npgsql;

namespace Evidence.Api.IntegrationTests;

/// <summary>
/// Plays the attacker: someone with direct database access (and enough rights to switch the
/// append-only trigger off) edits the log. The hash chain must notice. Runs on its own database
/// because it temporarily corrupts the shared chain; each scenario restores what it broke.
/// </summary>
public sealed class CustodyTamperingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly HttpClient _client = factory.As(TestUsers.Investigator);

    private async Task<List<long>> SeedFourEventsAsync()
    {
        var caseFile = await _client.CreateCaseFileAsync();
        var item = await _client.UploadOkAsync(caseFile.Id, RandomNumberGenerator.GetBytes(256));
        await _client.GetAsync($"/api/evidence/{item.Id}/content", Ct);
        await _client.GetAsync($"/api/evidence/{item.Id}/content?preview=true", Ct);
        await _client.GetAsync($"/api/evidence/{item.Id}/content", Ct);
        return (await _client.GetCustodyAsync(item.Id)).Select(e => e.Sequence).ToList();
    }

    /// <summary>Runs <paramref name="tamper"/> with the append-only triggers disabled, then re-enables them.</summary>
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

    [Fact]
    public async Task Editing_a_past_event_is_detected_and_reverting_it_restores_a_valid_chain()
    {
        var sequences = await SeedFourEventsAsync();
        var victim = sequences[1];
        Assert.True((await _client.VerifyChainAsync()).IsValid);

        await WithTriggersOffAsync(async c =>
        {
            await ExecuteAsync(c, $"UPDATE custody_events SET \"Actor\" = 'mallory' WHERE \"Sequence\" = {victim}");

            var broken = await _client.VerifyChainAsync();
            Assert.False(broken.IsValid);
            Assert.Equal(victim, broken.FirstInvalidSequence);
            Assert.Equal(ChainFailure.HashMismatch, broken.Reason);

            await ExecuteAsync(c, $"UPDATE custody_events SET \"Actor\" = 'investigator' WHERE \"Sequence\" = {victim}");
        });

        Assert.True((await _client.VerifyChainAsync()).IsValid);
    }

    [Fact]
    public async Task Editing_the_details_of_an_event_is_detected()
    {
        var sequences = await SeedFourEventsAsync();
        var victim = sequences[0];
        string original = string.Empty;

        await WithTriggersOffAsync(async c =>
        {
            await using (var read = new NpgsqlCommand($"SELECT \"DetailsJson\" FROM custody_events WHERE \"Sequence\" = {victim}", c))
            {
                original = (string)(await read.ExecuteScalarAsync(Ct))!;
            }

            await ExecuteAsync(c, $"UPDATE custody_events SET \"DetailsJson\" = '{{\"sizeBytes\":\"1\"}}' WHERE \"Sequence\" = {victim}");

            var broken = await _client.VerifyChainAsync();
            Assert.Equal(victim, broken.FirstInvalidSequence);
            Assert.Equal(ChainFailure.HashMismatch, broken.Reason);

            await using var restore = new NpgsqlCommand($"UPDATE custody_events SET \"DetailsJson\" = @d WHERE \"Sequence\" = {victim}", c);
            restore.Parameters.AddWithValue("d", original);
            await restore.ExecuteNonQueryAsync(Ct);
        });

        Assert.True((await _client.VerifyChainAsync()).IsValid);
    }

    [Fact]
    public async Task Deleting_an_event_is_detected_as_a_sequence_gap_and_putting_it_back_heals_the_chain()
    {
        var sequences = await SeedFourEventsAsync();
        var victim = sequences[2];

        await WithTriggersOffAsync(async c =>
        {
            await ExecuteAsync(c, $"CREATE TEMP TABLE removed AS SELECT * FROM custody_events WHERE \"Sequence\" = {victim}");
            await ExecuteAsync(c, $"DELETE FROM custody_events WHERE \"Sequence\" = {victim}");

            var broken = await _client.VerifyChainAsync();
            Assert.False(broken.IsValid);
            Assert.Equal(victim + 1, broken.FirstInvalidSequence);
            Assert.Equal(ChainFailure.SequenceGap, broken.Reason);

            await ExecuteAsync(c, "INSERT INTO custody_events SELECT * FROM removed");
        });

        Assert.True((await _client.VerifyChainAsync()).IsValid);
    }

    [Fact]
    public async Task A_forger_who_recomputes_one_hash_is_caught_one_event_later()
    {
        var sequences = await SeedFourEventsAsync();
        var victim = sequences[1];

        await WithTriggersOffAsync(async c =>
        {
            await ExecuteAsync(c, "CREATE TEMP TABLE backup AS SELECT * FROM custody_events");

            // Rewrite the event with a perfectly valid hash for the forged content.
            var forged = await ForgeAsync(c, victim);
            await using (var update = new NpgsqlCommand(
                "UPDATE custody_events SET \"Actor\" = 'mallory', \"Hash\" = @h WHERE \"Sequence\" = @s", c))
            {
                update.Parameters.AddWithValue("h", forged.Hash.Value);
                update.Parameters.AddWithValue("s", victim);
                await update.ExecuteNonQueryAsync(Ct);
            }

            var broken = await _client.VerifyChainAsync();
            Assert.Equal(victim + 1, broken.FirstInvalidSequence);
            Assert.Equal(ChainFailure.PreviousHashMismatch, broken.Reason);

            await ExecuteAsync(c, "DELETE FROM custody_events");
            await ExecuteAsync(c, "INSERT INTO custody_events SELECT * FROM backup");
        });

        Assert.True((await _client.VerifyChainAsync()).IsValid);
    }

    /// <summary>Re-computes, with the production code, what the hash of the event would be with a forged actor.</summary>
    private static async Task<CustodyEvent> ForgeAsync(NpgsqlConnection c, long sequence)
    {
        await using var read = new NpgsqlCommand(
            "SELECT \"Id\", \"CaseFileId\", \"EvidenceItemId\", \"Action\", \"OccurredAt\", \"DetailsJson\", \"PreviousHash\" " +
            "FROM custody_events WHERE \"Sequence\" = @s", c);
        read.Parameters.AddWithValue("s", sequence);
        await using var r = await read.ExecuteReaderAsync(Ct);
        Assert.True(await r.ReadAsync(Ct));

        var forged = (CustodyEvent)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(CustodyEvent));
        void Set(string name, object? value) =>
            typeof(CustodyEvent).GetProperty(name)!.SetValue(forged, value);
        Set(nameof(CustodyEvent.Sequence), sequence);
        Set(nameof(CustodyEvent.Id), r.GetGuid(0));
        Set(nameof(CustodyEvent.CaseFileId), r.GetGuid(1));
        Set(nameof(CustodyEvent.EvidenceItemId), r.IsDBNull(2) ? null : r.GetGuid(2));
        Set(nameof(CustodyEvent.Actor), "mallory");
        Set(nameof(CustodyEvent.Action), Enum.Parse<CustodyAction>(r.GetString(3)));
        Set(nameof(CustodyEvent.OccurredAt), r.GetFieldValue<DateTimeOffset>(4));
        Set(nameof(CustodyEvent.DetailsJson), r.GetString(5));
        Set(nameof(CustodyEvent.PreviousHash), Sha256Hash.Parse(r.GetString(6)));
        Set(nameof(CustodyEvent.Hash), forged.ComputeHash());
        return forged;
    }
}
