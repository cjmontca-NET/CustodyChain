using Evidence.Domain;
using Evidence.Infrastructure.Blockchain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Evidence.Infrastructure.Persistence;

internal sealed class CaseFileConfiguration : IEntityTypeConfiguration<CaseFile>
{
    public void Configure(EntityTypeBuilder<CaseFile> builder)
    {
        builder.ToTable("case_files");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Reference).HasConversion<CaseFileReferenceConverter>().HasMaxLength(16).IsRequired();
        builder.HasIndex(c => c.Reference).IsUnique();
        builder.Property(c => c.Title).HasMaxLength(300).IsRequired();
        // Concurrency token: two simultaneous seals cannot both succeed (and log two Sealed events).
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(16).IsConcurrencyToken();
        builder.Property(c => c.CreatedBy).HasMaxLength(200).IsRequired();

        builder.HasMany(c => c.Items).WithOne().HasForeignKey(i => i.CaseFileId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(c => c.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class EvidenceItemConfiguration : IEntityTypeConfiguration<EvidenceItem>
{
    public void Configure(EntityTypeBuilder<EvidenceItem> builder)
    {
        builder.ToTable("evidence_items");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever(); // client-generated: avoids EF treating new items as modified
        builder.Property(i => i.OriginalFileName).HasMaxLength(500).IsRequired();
        builder.Property(i => i.ContentType).HasMaxLength(200).IsRequired();
        builder.Property(i => i.Sha256).IsRequired();
        builder.Property(i => i.BlobName).HasMaxLength(Sha256Hash.HexLength).IsRequired();
        builder.Property(i => i.UploadedBy).HasMaxLength(200).IsRequired();
        // Concurrency token: two simultaneous transfers cannot both claim to start from the same custodian.
        builder.Property(i => i.CurrentCustodian).HasMaxLength(200).IsRequired().IsConcurrencyToken();
        builder.Property(i => i.Classification).HasMaxLength(100);
        builder.Property(i => i.RedactionStatus).HasConversion<string>().HasMaxLength(16);
        builder.PrimitiveCollection(i => i.Tags).HasField("_tags").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasOne<EvidenceItem>().WithMany().HasForeignKey(i => i.DerivedFromId).OnDelete(DeleteBehavior.Restrict);

        // Business rule 2, enforced in the database as well: no duplicate hash within a case file.
        builder.HasIndex(i => new { i.CaseFileId, i.Sha256 }).IsUnique();
    }
}

internal sealed class CustodyEventConfiguration : IEntityTypeConfiguration<CustodyEvent>
{
    public void Configure(EntityTypeBuilder<CustodyEvent> builder)
    {
        builder.ToTable("custody_events");
        builder.HasKey(e => e.Sequence);
        builder.Property(e => e.Sequence).ValueGeneratedNever(); // assigned under the chain lock: gapless
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.HasIndex(e => e.Id).IsUnique();
        builder.Property(e => e.Actor).HasMaxLength(200).IsRequired();
        builder.Property(e => e.Action).HasConversion<string>().HasMaxLength(32);
        // text, NOT jsonb: jsonb normalises key order/whitespace and would change the bytes that were hashed.
        builder.Property(e => e.DetailsJson).HasColumnType("text").IsRequired();
        builder.Property(e => e.PreviousHash).IsRequired();
        builder.Property(e => e.Hash).IsRequired();

        // One successor per event: the chain cannot fork.
        builder.HasIndex(e => e.PreviousHash).IsUnique();
        builder.HasIndex(e => new { e.EvidenceItemId, e.Sequence });
        builder.HasIndex(e => new { e.CaseFileId, e.Sequence });
    }
}

internal sealed class AnchorBatchConfiguration : IEntityTypeConfiguration<AnchorBatch>
{
    public void Configure(EntityTypeBuilder<AnchorBatch> builder)
    {
        builder.ToTable("anchor_batches", t => t.HasCheckConstraint("ck_anchor_batches_range", "\"FromSequence\" >= 1 AND \"FromSequence\" <= \"ToSequence\""));
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever(); // = the on-chain batch id, assigned under the batch lock
        builder.Property(b => b.MerkleRoot).IsRequired();
        builder.Property(b => b.ContractAddress).HasMaxLength(42).IsRequired();
        builder.Property(b => b.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(b => b.TxHash).HasMaxLength(66);
        builder.Property(b => b.LastError).HasMaxLength(1000);

        // Ranges never overlap: they are cut one after another under a lock, and a start is unique.
        builder.HasIndex(b => b.FromSequence).IsUnique();
        builder.HasIndex(b => b.ToSequence).IsUnique();
        builder.HasIndex(b => b.Status);
    }
}

internal sealed class AnchorDeploymentConfiguration : IEntityTypeConfiguration<AnchorDeployment>
{
    public void Configure(EntityTypeBuilder<AnchorDeployment> builder)
    {
        builder.ToTable("anchor_deployments");
        builder.HasKey(d => new { d.ChainId, d.Address });
        builder.Property(d => d.Address).HasMaxLength(42);
        builder.Property(d => d.TxHash).HasMaxLength(66).IsRequired();
    }
}

internal sealed class AnalysisProposalConfiguration : IEntityTypeConfiguration<AnalysisProposal>
{
    public void Configure(EntityTypeBuilder<AnalysisProposal> builder)
    {
        builder.ToTable("analysis_proposals");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Kind).HasConversion<string>().HasMaxLength(16);
        // Concurrency token: two custodians approving the same proposal at once cannot both apply it.
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(16).IsConcurrencyToken();
        builder.Property(p => p.PayloadJson).HasColumnType("jsonb").IsRequired();
        builder.Property(p => p.ProposedBy).HasMaxLength(200).IsRequired();
        builder.Property(p => p.DecidedBy).HasMaxLength(200);

        builder.HasOne<EvidenceItem>().WithMany().HasForeignKey(p => p.EvidenceItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EvidenceItem>().WithMany().HasForeignKey(p => p.ResultEvidenceItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => new { p.EvidenceItemId, p.ProposedAt });
    }
}
