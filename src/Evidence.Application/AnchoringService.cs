using Evidence.Domain;
using Microsoft.Extensions.Logging;

namespace Evidence.Application;

/// <summary>Summary of one <see cref="AnchoringService.RunOnceAsync"/> pass.</summary>
public sealed record AnchoringRun(int BatchesCreated, int BatchesSubmitted, int BatchesConfirmed, int Failures)
{
    public bool DidWork => BatchesCreated + BatchesSubmitted + BatchesConfirmed > 0;
}

/// <summary>
/// One pass of the anchoring loop: drive open batches towards <c>Confirmed</c>, then cut new ones.
/// <para>
/// Batches are processed strictly in id order and a failure stops the pass, because the contract requires
/// strictly increasing batch ids. It is restart-safe and idempotent: before sending, the contract is asked
/// whether the batch is already there (the process may have crashed after the transaction was accepted).
/// </para>
/// </summary>
public sealed class AnchoringService(
    IAnchorBatches batches,
    IAnchorRegistry registry,
    AnchoringOptions options,
    AnchoringMetrics metrics,
    TimeProvider clock,
    ILogger<AnchoringService> logger)
{
    public async Task<AnchoringRun> RunOnceAsync(CancellationToken ct)
    {
        int created = 0, submitted = 0, confirmed = 0, failures = 0;

        var open = await batches.GetOpenAsync(ct);
        var stalled = false;
        foreach (var batch in open)
        {
            var outcome = await AdvanceAsync(batch, ct);
            submitted += outcome.Submitted ? 1 : 0;
            confirmed += outcome.Confirmed ? 1 : 0;
            failures += outcome.Failed ? 1 : 0;
            if (outcome.Confirmed)
            {
                continue;
            }

            // Not confirmed (still waiting, or failed): later batches must not overtake this one.
            stalled = true;
            break;
        }

        if (!stalled)
        {
            AnchorTarget? target = null;
            for (var i = 0; i < options.MaxBatchesPerRun; i++)
            {
                target ??= await registry.GetTargetAsync(ct);
                var batch = await batches.CreateNextAsync(options, target, clock.GetUtcNow(), ct);
                if (batch is null)
                {
                    break;
                }

                created++;
                logger.LogInformation(
                    "Batch {BatchId} created for custody events {From}..{To} (root {Root})",
                    batch.Id, batch.FromSequence, batch.ToSequence, batch.MerkleRoot);

                var outcome = await AdvanceAsync(batch, ct);
                submitted += outcome.Submitted ? 1 : 0;
                confirmed += outcome.Confirmed ? 1 : 0;
                failures += outcome.Failed ? 1 : 0;
                if (!outcome.Confirmed)
                {
                    break;
                }
            }
        }

        metrics.Observe(await batches.GetStatsAsync(ct));
        return new AnchoringRun(created, submitted, confirmed, failures);
    }

    private sealed record Outcome(bool Submitted = false, bool Confirmed = false, bool Failed = false);

    private async Task<Outcome> AdvanceAsync(AnchorBatch batch, CancellationToken ct)
    {
        var submitted = false;
        try
        {
            if (batch.Status is AnchorStatus.Pending or AnchorStatus.Failed)
            {
                var onChain = await registry.GetBatchAsync(batch, ct);
                if (onChain is not null)
                {
                    if (onChain.Root != batch.MerkleRoot
                        || onChain.FromSequence != batch.FromSequence
                        || onChain.ToSequence != batch.ToSequence)
                    {
                        // Never overwrite or "fix": this needs a human. The batch stays Failed with the reason.
                        return await FailAsync(batch,
                            $"The contract already holds a different root for batch {batch.Id}: {onChain.Root} "
                            + $"({onChain.FromSequence}..{onChain.ToSequence}).", ct);
                    }

                    // Crash recovery: the root is already there, we only lost track of the transaction.
                    var location = await registry.FindAnchorAsync(batch, ct)
                        ?? throw new AnchorRegistryException($"Batch {batch.Id} is on-chain but its RootAnchored log was not found.");
                    batch.MarkSubmitted(location.TxHash, clock.GetUtcNow());
                    logger.LogInformation("Batch {BatchId} was already on-chain in {TxHash}; resuming", batch.Id, location.TxHash);
                }
                else
                {
                    var txHash = await registry.SubmitAsync(batch, ct);
                    batch.MarkSubmitted(txHash, clock.GetUtcNow());
                    logger.LogInformation("Batch {BatchId} submitted in {TxHash}", batch.Id, txHash);
                }

                // Persist the hash immediately: it is what lets a restart find the transaction again.
                await batches.SaveAsync(batch, ct);
                submitted = true;
            }

            var status = await registry.GetTransactionAsync(batch.TxHash!, ct);
            switch (status.State)
            {
                case TransactionState.Included when status.Confirmations >= options.RequiredConfirmations:
                    batch.MarkConfirmed(batch.TxHash!, status.BlockNumber!.Value, clock.GetUtcNow());
                    await batches.SaveAsync(batch, ct);
                    metrics.BatchAnchored(status.GasUsed);
                    logger.LogInformation(
                        "Batch {BatchId} confirmed in block {Block} ({TxHash})", batch.Id, batch.BlockNumber, batch.TxHash);
                    return new Outcome(submitted, Confirmed: true);

                case TransactionState.Reverted:
                    return await FailAsync(batch, $"Transaction {batch.TxHash} reverted.", ct, submitted);

                case TransactionState.Unknown
                    when clock.GetUtcNow() - (batch.SubmittedAt ?? batch.CreatedAt) > options.TransactionLostAfter:
                    batch.ResetToPending($"Transaction {batch.TxHash} was lost; resending.");
                    await batches.SaveAsync(batch, ct);
                    logger.LogWarning("Batch {BatchId}: transaction lost, will resend", batch.Id);
                    return new Outcome(submitted, Failed: true);

                default:
                    return new Outcome(submitted); // waiting for the block / confirmations
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await FailAsync(batch, ex.Message, ct, submitted, ex);
        }
    }

    private async Task<Outcome> FailAsync(
        AnchorBatch batch, string error, CancellationToken ct, bool submitted = false, Exception? ex = null)
    {
        batch.MarkFailed(error);
        await batches.SaveAsync(batch, ct);
        metrics.AttemptFailed();
        logger.LogError(ex, "Batch {BatchId} failed (attempt {Attempts}): {Error}", batch.Id, batch.Attempts, error);
        return new Outcome(submitted, Failed: true);
    }
}
