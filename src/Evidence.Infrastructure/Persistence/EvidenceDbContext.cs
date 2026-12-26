using Evidence.Domain;
using Evidence.Infrastructure.Blockchain;
using Microsoft.EntityFrameworkCore;

namespace Evidence.Infrastructure.Persistence;

public sealed class EvidenceDbContext(DbContextOptions<EvidenceDbContext> options) : DbContext(options)
{
    public const string ReferenceSequence = "case_file_reference_seq";

    /// <summary>Arbitrary constant: every writer of the custody chain takes this transaction-scoped lock.</summary>
    private const long CustodyChainLockKey = 0x43555354; // "CUST"

    /// <summary>Held while an anchor batch is cut, so two workers can never reserve overlapping ranges.</summary>
    public const long AnchorBatchLockKey = 0x414E4348; // "ANCH"

    private readonly List<CustodyEvent> _pendingCustodyEvents = [];

    public DbSet<CaseFile> CaseFiles => Set<CaseFile>();
    public DbSet<EvidenceItem> EvidenceItems => Set<EvidenceItem>();
    public DbSet<CustodyEvent> CustodyEvents => Set<CustodyEvent>();
    public DbSet<AnchorBatch> AnchorBatches => Set<AnchorBatch>();
    public DbSet<AnalysisProposal> AnalysisProposals => Set<AnalysisProposal>();
    public DbSet<AnchorDeployment> AnchorDeployments => Set<AnchorDeployment>();

    /// <summary>Stages a draft event. It is chained and inserted by the next <c>SaveChangesAsync</c>.</summary>
    public void StageCustodyEvent(CustodyEvent draft)
    {
        if (draft.IsChained)
        {
            throw new InvalidOperationException("Only draft custody events can be recorded.");
        }

        _pendingCustodyEvents.Add(draft);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasSequence<long>(ReferenceSequence).StartsAt(1);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(EvidenceDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Sha256Hash>()
            .HaveConversion<Sha256HashConverter>()
            .HaveMaxLength(Sha256Hash.HexLength);
        configurationBuilder.Properties<Bytes32>()
            .HaveConversion<Bytes32Converter>()
            .HaveMaxLength(66);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardAppendOnly();
        if (_pendingCustodyEvents.Count > 0)
        {
            throw new NotSupportedException("Custody events must be saved with SaveChangesAsync.");
        }

        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <summary>
    /// Business change + custody events commit together or not at all. Chaining happens inside the
    /// transaction, after taking an advisory lock, so concurrent writers produce a gapless,
    /// strictly linear chain (a unique index on <c>PreviousHash</c> backs this up).
    /// </summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardAppendOnly();
        if (_pendingCustodyEvents.Count == 0)
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        var pending = _pendingCustodyEvents.ToList();
        _pendingCustodyEvents.Clear();

        await using var ownTransaction = Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;

        await Database.ExecuteSqlRawAsync(
            $"SELECT pg_advisory_xact_lock({CustodyChainLockKey})", cancellationToken);

        var last = await CustodyEvents.AsNoTracking()
            .OrderByDescending(e => e.Sequence)
            .FirstOrDefaultAsync(cancellationToken);

        foreach (var draft in pending)
        {
            draft.Chain(last);
            CustodyEvents.Add(draft);
            last = draft;
        }

        var written = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (ownTransaction is not null)
        {
            await ownTransaction.CommitAsync(cancellationToken);
        }

        return written;
    }

    private void GuardAppendOnly()
    {
        foreach (var entry in ChangeTracker.Entries<CustodyEvent>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("Custody events are append-only: they cannot be updated or deleted.");
            }
        }
    }
}
