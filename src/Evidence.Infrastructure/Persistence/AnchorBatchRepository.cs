using Evidence.Application;
using Evidence.Domain;
using Microsoft.EntityFrameworkCore;

namespace Evidence.Infrastructure.Persistence;

internal sealed class AnchorBatchRepository(EvidenceDbContext db) : IAnchorBatches
{
    public async Task<AnchorBatch?> CreateNextAsync(
        AnchoringOptions options, AnchorTarget target, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_xact_lock({EvidenceDbContext.AnchorBatchLockKey})", ct);

        var last = await db.AnchorBatches.AsNoTracking()
            .OrderByDescending(b => b.Id)
            .Select(b => new { b.Id, b.ToSequence })
            .FirstOrDefaultAsync(ct);

        var afterSequence = last?.ToSequence ?? 0;
        var events = await db.CustodyEvents.AsNoTracking()
            .Where(e => e.Sequence > afterSequence)
            .OrderBy(e => e.Sequence)
            .Take(options.MaxBatchEvents)
            .ToListAsync(ct);

        if (events.Count == 0)
        {
            return null;
        }

        // Cut when M events are waiting or the oldest one has waited N minutes (events are committed in sequence
        // order, so nothing with a lower sequence can appear later).
        var full = events.Count >= options.MaxBatchEvents;
        var old = now - events[0].OccurredAt >= options.MaxBatchAge;
        if (!full && !old)
        {
            return null;
        }

        var batch = AnchorBatch.Create((last?.Id ?? 0) + 1, events, target.ChainId, target.ContractAddress, now);
        db.AnchorBatches.Add(batch);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return batch;
    }

    public async Task<IReadOnlyList<AnchorBatch>> GetOpenAsync(CancellationToken ct) =>
        await db.AnchorBatches
            .Where(b => b.Status != AnchorStatus.Confirmed)
            .OrderBy(b => b.Id)
            .ToListAsync(ct);

    public async Task SaveAsync(AnchorBatch batch, CancellationToken ct)
    {
        if (db.Entry(batch).State == EntityState.Detached)
        {
            db.AnchorBatches.Update(batch);
        }

        await db.SaveChangesAsync(ct);
    }

    public Task<AnchorBatch?> FindCoveringAsync(long sequence, CancellationToken ct) =>
        db.AnchorBatches.AsNoTracking()
            .Where(b => b.FromSequence <= sequence && b.ToSequence >= sequence)
            .SingleOrDefaultAsync(ct);

    public async Task<AnchoringStats> GetStatsAsync(CancellationToken ct)
    {
        var latest = await db.CustodyEvents.AsNoTracking().MaxAsync(e => (long?)e.Sequence, ct) ?? 0;
        var lastConfirmed = await db.AnchorBatches.AsNoTracking()
            .Where(b => b.Status == AnchorStatus.Confirmed)
            .OrderByDescending(b => b.Id)
            .Select(b => new { b.ToSequence, b.ConfirmedAt })
            .FirstOrDefaultAsync(ct);
        return new AnchoringStats(latest, lastConfirmed?.ToSequence ?? 0, lastConfirmed?.ConfirmedAt);
    }
}
