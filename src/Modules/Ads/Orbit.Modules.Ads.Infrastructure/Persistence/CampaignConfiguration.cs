using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Infrastructure.Persistence;

internal sealed class CampaignConfiguration : IEntityTypeConfiguration<Campaign>
{
    private static readonly ValueConverter<IReadOnlyList<Guid>, string> GuidListConverter = new(
        v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
        v => string.IsNullOrWhiteSpace(v)
            ? Array.Empty<Guid>()
            : JsonSerializer.Deserialize<Guid[]>(v, (JsonSerializerOptions?)null) ?? Array.Empty<Guid>());

    private static readonly ValueComparer<IReadOnlyList<Guid>> GuidListComparer = new(
        (left, right) => left != null && right != null && left.SequenceEqual(right),
        list => list.Aggregate(0, static (acc, item) => HashCode.Combine(acc, item)),
        list => list.ToArray());

    private static readonly ValueConverter<IReadOnlyList<string>, string> StringListConverter = new(
        v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
        v => string.IsNullOrWhiteSpace(v)
            ? Array.Empty<string>()
            : JsonSerializer.Deserialize<string[]>(v, (JsonSerializerOptions?)null) ?? Array.Empty<string>());

    private static readonly ValueComparer<IReadOnlyList<string>> StringListComparer = new(
        (left, right) => left != null && right != null && left.SequenceEqual(right, StringComparer.Ordinal),
        list => list.Aggregate(0, static (acc, item) => HashCode.Combine(acc, StringComparer.Ordinal.GetHashCode(item))),
        list => list.ToArray());

    public void Configure(EntityTypeBuilder<Campaign> builder)
    {
        builder.ToTable("campaigns", table =>
        {
            table.HasCheckConstraint("ck_campaigns_bid_positive", "bid_max_cpc_minor_units > 0");
            table.HasCheckConstraint("ck_campaigns_daily_budget_positive", "daily_budget_limit_minor_units > 0");
            table.HasCheckConstraint(
                "ck_campaigns_daily_budget_spent_valid",
                "daily_budget_spent_minor_units >= 0 AND daily_budget_spent_minor_units <= daily_budget_limit_minor_units");
            table.HasCheckConstraint(
                "ck_campaigns_bid_within_budget",
                "bid_max_cpc_minor_units <= daily_budget_limit_minor_units AND bid_currency = daily_budget_currency");
            table.HasCheckConstraint(
                "ck_campaigns_schedule_valid",
                "(schedule_starts_at IS NULL AND schedule_ends_at IS NULL) OR (schedule_starts_at IS NOT NULL AND schedule_ends_at IS NOT NULL AND schedule_ends_at > schedule_starts_at)");
            table.HasCheckConstraint(
                "ck_campaigns_quality_score_valid",
                "quality_score IS NULL OR (quality_score > 0 AND quality_score <= 1.0000)");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => CampaignId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.Name)
            .HasColumnName("name")
            .HasMaxLength(Campaign.MaxNameLength)
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(24)
            .IsRequired();

        builder.ComplexProperty(x => x.Bid, bid =>
        {
            bid.Property(b => b.MaxCpcMinorUnits)
                .HasColumnName("bid_max_cpc_minor_units")
                .IsRequired();

            bid.Property(b => b.Currency)
                .HasColumnName("bid_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.ComplexProperty(x => x.DailyBudget, budget =>
        {
            budget.Property(b => b.LimitMinorUnits)
                .HasColumnName("daily_budget_limit_minor_units")
                .IsRequired();

            budget.Property(b => b.SpentTodayMinorUnits)
                .HasColumnName("daily_budget_spent_minor_units")
                .IsRequired();

            budget.Property(b => b.Currency)
                .HasColumnName("daily_budget_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();

            budget.Property(b => b.BudgetDate)
                .HasColumnName("daily_budget_date")
                .IsRequired();
        });

        builder.OwnsOne(x => x.Targeting, targeting =>
        {
            targeting.Property(t => t.ProductIds)
                .HasColumnName("targeting_product_ids")
                .HasColumnType("jsonb")
                .HasConversion(GuidListConverter, GuidListComparer)
                .IsRequired();

            targeting.Property(t => t.CategoryIds)
                .HasColumnName("targeting_category_ids")
                .HasColumnType("jsonb")
                .HasConversion(GuidListConverter, GuidListComparer)
                .IsRequired();

            targeting.Property(t => t.Keywords)
                .HasColumnName("targeting_keywords")
                .HasColumnType("jsonb")
                .HasConversion(StringListConverter, StringListComparer)
                .IsRequired();
        });
        builder.Navigation(x => x.Targeting).IsRequired();

        builder.OwnsOne(x => x.Schedule, schedule =>
        {
            schedule.Property(s => s.Start).HasColumnName("schedule_starts_at");
            schedule.Property(s => s.End).HasColumnName("schedule_ends_at");
        });

        builder.Property(x => x.PauseReason)
            .HasColumnName("pause_reason")
            .HasMaxLength(Campaign.MaxPauseReasonLength);

        builder.Property<decimal?>("QualityScore")
            .HasColumnName("quality_score")
            .HasPrecision(5, 4);

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => new { x.StoreId, x.Status })
            .HasDatabaseName("ix_campaigns_store_status");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_campaigns_created_at_id");
    }
}
