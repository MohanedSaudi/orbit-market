using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Catalog.Domain.StoreCopies;

namespace Orbit.Modules.Catalog.Infrastructure.Persistence;

internal sealed class StoreSummaryConfiguration : IEntityTypeConfiguration<StoreSummary>
{
    public void Configure(EntityTypeBuilder<StoreSummary> builder)
    {
        builder.ToTable("store_summaries");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => StoreSummaryId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.Name)
            .HasColumnName("name")
            .HasMaxLength(StoreSummary.MaxNameLength)
            .IsRequired();

        builder.Property(x => x.NameAr)
            .HasColumnName("name_ar")
            .HasMaxLength(StoreSummary.MaxNameLength);

        builder.Property(x => x.IsActive)
            .HasColumnName("is_active")
            .IsRequired();

        builder.Property(x => x.SourceAggregateVersion)
            .HasColumnName("source_aggregate_version")
            .IsRequired();

        builder.Property(x => x.RefreshedAt)
            .HasColumnName("refreshed_at")
            .IsRequired();

        builder.HasIndex(x => x.IsActive)
            .HasDatabaseName("ix_store_summaries_is_active");
    }
}
