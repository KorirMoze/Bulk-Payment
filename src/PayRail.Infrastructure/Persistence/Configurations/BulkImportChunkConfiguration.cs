using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayRail.Domain.Batches;
using PayRail.Domain.Ingestion;

using PayRail.Infrastructure.Persistence.Schema;

namespace PayRail.Infrastructure.Persistence.Configurations;

internal sealed class BulkImportChunkConfiguration : IEntityTypeConfiguration<BulkImportChunk>
{
    public void Configure(EntityTypeBuilder<BulkImportChunk> builder)
    {
        builder.ToTable("bulk_import_chunks");
        builder.HasKey(x => x.Id);
        builder.HasTenantRowLevelSecurity();
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.ReservedAmount).HasColumnType("numeric(19,4)");
        builder.HasIndex(x => new { x.TenantId, x.BatchId, x.ChunkIndex }).IsUnique();

        builder.HasOne<PayoutBatch>()
            .WithMany()
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
