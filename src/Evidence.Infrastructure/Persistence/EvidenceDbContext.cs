using Evidence.Domain;
using Microsoft.EntityFrameworkCore;

namespace Evidence.Infrastructure.Persistence;

public sealed class EvidenceDbContext(DbContextOptions<EvidenceDbContext> options) : DbContext(options)
{
    public const string ReferenceSequence = "case_file_reference_seq";

    public DbSet<CaseFile> CaseFiles => Set<CaseFile>();
    public DbSet<EvidenceItem> EvidenceItems => Set<EvidenceItem>();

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
    }
}
