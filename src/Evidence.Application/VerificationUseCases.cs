using Evidence.Domain;

namespace Evidence.Application;

public enum VerificationStatus
{
    /// <summary>File, chain and every event match what is anchored on-chain.</summary>
    Verified,

    /// <summary>Something does not match: the file, the chain, or an anchored root.</summary>
    Tampered,

    /// <summary>Nothing is wrong, but some events are not yet confirmed on-chain (can be verified later).</summary>
    NotYetAnchored,
}

public sealed record FileCheck(string StoredSha256, string? RecomputedSha256, bool Matches, string? Problem);

public sealed record ChainCheck(bool IsValid, long FromSequence, long EventsChecked, long? FirstInvalidSequence, string? Reason);

/// <summary>Everything a third party needs to re-check one event against the contract on their own.</summary>
public sealed record MerkleProofReport(
    long BatchId,
    long ChainId,
    string ContractAddress,
    string TxHash,
    long BlockNumber,
    string Leaf,
    IReadOnlyList<string> Proof,
    string ComputedRoot,
    string OnChainRoot,
    bool Valid,
    string? ContractUrl = null,
    string? TransactionUrl = null);

public enum EventAnchorState
{
    Anchored,
    NotYetAnchored,
    Tampered,
}

public sealed record EventAnchorCheck(
    long Sequence,
    Guid EventId,
    string Action,
    string EventHash,
    EventAnchorState State,
    MerkleProofReport? Merkle,
    string? Problem);

public sealed record VerificationReport(
    Guid EvidenceItemId,
    Guid CaseFileId,
    VerificationStatus Status,
    FileCheck File,
    ChainCheck Chain,
    IReadOnlyList<EventAnchorCheck> Events,
    string Summary);

/// <summary>Verification of an uploaded file: is it registered, and do its records check out?</summary>
public sealed record FileVerificationReport(
    string Sha256,
    bool Registered,
    VerificationStatus? Status,
    IReadOnlyList<VerificationReport> Matches);

/// <summary>
/// Independent re-check of an evidence item. It trusts nothing stored by the API except the raw records:
/// the file is re-hashed from blob storage, the custody chain is recomputed from the item's first event to the tip,
/// and each event is proven against the Merkle root <em>read from the contract</em>, with the tree rebuilt from
/// hashes recomputed from the stored event fields.
/// </summary>
public sealed class VerificationUseCases(
    ICaseFileRepository repository,
    ICustodyLog custodyLog,
    IAnchorBatches anchorBatches,
    IAnchorRegistry registry,
    IEvidenceStorage storage)
{
    private const int MaxFileMatches = 20;

    public async Task<VerificationReport> VerifyEvidenceAsync(Guid evidenceItemId, CancellationToken ct)
    {
        var item = await repository.GetEvidenceItemAsync(evidenceItemId, ct)
            ?? throw new EvidenceItemNotFoundException(evidenceItemId);
        return await VerifyItemAsync(item, ct);
    }

    public async Task<FileVerificationReport> VerifyFileAsync(Stream content, CancellationToken ct)
    {
        await using var hashing = new HashingReadStream(content);
        await hashing.CopyToAsync(Stream.Null, ct);
        var hash = hashing.GetHash();

        var items = await repository.FindEvidenceByHashAsync(hash, MaxFileMatches, ct);
        var reports = new List<VerificationReport>();
        foreach (var item in items)
        {
            reports.Add(await VerifyItemAsync(item, ct));
        }

        return new FileVerificationReport(hash.Value, reports.Count > 0, reports.Count > 0 ? Worst(reports) : null, reports);
    }

    private async Task<VerificationReport> VerifyItemAsync(EvidenceItem item, CancellationToken ct)
    {
        var file = await CheckFileAsync(item, ct);

        var events = await custodyLog.ListForEvidenceAsync(item.Id, item.CaseFileId, ct);
        var first = events.Count > 0 ? events[0].Sequence : 1;
        var chainResult = events.Count > 0
            ? await custodyLog.VerifyChainFromAsync(first, ct)
            : new ChainVerification(false, 0, null, "NoCustodyEvents");
        var chain = new ChainCheck(
            chainResult.IsValid, first, chainResult.EventsChecked, chainResult.FirstInvalidSequence, chainResult.Reason);

        var checks = new List<EventAnchorCheck>();
        var treeCache = new Dictionary<long, BatchEvidence>();
        foreach (var e in events)
        {
            checks.Add(await CheckEventAsync(e, treeCache, ct));
        }

        var tampered = !file.Matches || !chain.IsValid || checks.Any(c => c.State == EventAnchorState.Tampered);
        var status = tampered
            ? VerificationStatus.Tampered
            : checks.Any(c => c.State == EventAnchorState.NotYetAnchored)
                ? VerificationStatus.NotYetAnchored
                : VerificationStatus.Verified;

        return new VerificationReport(item.Id, item.CaseFileId, status, file, chain, checks, Summarise(status, file, chain, checks));
    }

    private async Task<FileCheck> CheckFileAsync(EvidenceItem item, CancellationToken ct)
    {
        try
        {
            await using var stream = await storage.OpenReadAsync(ContainerNaming.For(item.CaseFileId), item.BlobName, ct);
            await using var hashing = new HashingReadStream(stream);
            await hashing.CopyToAsync(Stream.Null, ct);
            var actual = hashing.GetHash();
            return actual == item.Sha256
                ? new FileCheck(item.Sha256.Value, actual.Value, true, null)
                : new FileCheck(item.Sha256.Value, actual.Value, false, "The stored content no longer matches its registered SHA-256.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new FileCheck(item.Sha256.Value, null, false, $"The stored content could not be read: {ex.Message}");
        }
    }

    private sealed record BatchEvidence(OnChainBatch? OnChain, IReadOnlyList<CustodyEvent> Events, MerkleTree? Tree);

    private async Task<EventAnchorCheck> CheckEventAsync(
        CustodyEvent e, Dictionary<long, BatchEvidence> cache, CancellationToken ct)
    {
        EventAnchorCheck Result(EventAnchorState state, MerkleProofReport? proof = null, string? problem = null) =>
            new(e.Sequence, e.Id, e.Action.ToString(), e.Hash.Value, state, proof, problem);

        var batch = await anchorBatches.FindCoveringAsync(e.Sequence, ct);
        if (batch is not { Status: AnchorStatus.Confirmed })
        {
            return Result(EventAnchorState.NotYetAnchored, problem: batch is null ? null : $"Batch {batch.Id} is {batch.Status}.");
        }

        if (!cache.TryGetValue(batch.Id, out var evidence))
        {
            var onChain = await registry.GetBatchAsync(batch, ct);
            var rows = await custodyLog.ListRangeAsync(batch.FromSequence, batch.ToSequence, ct);
            // Leaves come from hashes RECOMPUTED from the stored fields, not from the stored Hash column:
            // editing a row changes its leaf even if someone also kept the old hash.
            var tree = rows.Count == 0 ? null : new MerkleTree(rows.Select(r => MerkleTree.LeafOf(r.ComputeHash())));
            evidence = new BatchEvidence(onChain, rows, tree);
            cache[batch.Id] = evidence;
        }

        if (evidence.OnChain is null)
        {
            return Result(EventAnchorState.Tampered, problem: $"The contract has no root for batch {batch.Id}.");
        }

        if (evidence.Events.Count != batch.EventCount || evidence.Tree is null)
        {
            return Result(EventAnchorState.Tampered,
                problem: $"Batch {batch.Id} covers {batch.EventCount} events but {evidence.Events.Count} are stored.");
        }

        var index = (int)(e.Sequence - batch.FromSequence);
        var leaf = MerkleTree.LeafOf(e.ComputeHash());
        var proof = evidence.Tree.GetProof(index);
        var valid = evidence.Tree.Root == evidence.OnChain.Root
                    && MerkleTree.Verify(evidence.OnChain.Root, leaf, proof);

        var report = new MerkleProofReport(
            batch.Id, batch.ChainId, batch.ContractAddress, batch.TxHash ?? string.Empty, batch.BlockNumber ?? 0,
            leaf.ToString(), proof.Select(p => p.ToString()).ToList(),
            evidence.Tree.Root.ToString(), evidence.OnChain.Root.ToString(), valid,
            BlockExplorer.ContractUrl(batch.ChainId, batch.ContractAddress),
            BlockExplorer.TransactionUrl(batch.ChainId, batch.TxHash ?? string.Empty));

        return valid
            ? Result(EventAnchorState.Anchored, report)
            : Result(EventAnchorState.Tampered, report,
                $"The Merkle root rebuilt from the stored events ({report.ComputedRoot}) differs from the one on-chain ({report.OnChainRoot}).");
    }

    private static VerificationStatus Worst(IEnumerable<VerificationReport> reports)
    {
        var all = reports.Select(r => r.Status).ToList();
        return all.Contains(VerificationStatus.Tampered) ? VerificationStatus.Tampered
            : all.Contains(VerificationStatus.NotYetAnchored) ? VerificationStatus.NotYetAnchored
            : VerificationStatus.Verified;
    }

    private static string Summarise(
        VerificationStatus status, FileCheck file, ChainCheck chain, IReadOnlyList<EventAnchorCheck> events)
    {
        if (status == VerificationStatus.Verified)
        {
            return $"File hash, custody chain and all {events.Count} events match the roots anchored on-chain.";
        }

        var problems = new List<string>();
        if (!file.Matches)
        {
            problems.Add(file.Problem ?? "file mismatch");
        }

        if (!chain.IsValid)
        {
            problems.Add($"custody chain broken at sequence {chain.FirstInvalidSequence} ({chain.Reason})");
        }

        problems.AddRange(events.Where(e => e.State == EventAnchorState.Tampered).Select(e => $"event {e.Sequence}: {e.Problem}"));
        if (problems.Count > 0)
        {
            return string.Join("; ", problems);
        }

        var waiting = events.Count(e => e.State == EventAnchorState.NotYetAnchored);
        return $"{waiting} of {events.Count} events are not confirmed on-chain yet; everything else is consistent.";
    }
}
