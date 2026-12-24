using Evidence.Domain;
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
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(16);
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
        builder.Property(i => i.Classification).HasMaxLength(100);
        builder.Property(i => i.RedactionStatus).HasConversion<string>().HasMaxLength(16);
        builder.PrimitiveCollection(i => i.Tags).HasField("_tags").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasOne<EvidenceItem>().WithMany().HasForeignKey(i => i.DerivedFromId).OnDelete(DeleteBehavior.Restrict);

        // Business rule 2, enforced in the database as well: no duplicate hash within a case file.
        builder.HasIndex(i => new { i.CaseFileId, i.Sha256 }).IsUnique();
    }
}
