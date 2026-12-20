using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Infrastructure.Fraud;

namespace Orbit.Modules.Ads.Infrastructure.Clicks;

internal sealed class AdClickConfiguration : IEntityTypeConfiguration<AdClick>
{
    public void Configure(EntityTypeBuilder<AdClick> builder)
    {
        builder.ToTable("ad_clicks", table =>
        {
            table.HasCheckConstraint("ck_ad_clicks_slot_position_positive", "slot_position >= 1");
            table.HasCheckConstraint("ck_ad_clicks_charged_non_negative", "charged_amount_minor_units >= 0");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => AdClickId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.AuctionId)
            .HasColumnName("auction_id")
            .IsRequired();

        builder.Property(x => x.CampaignId)
            .HasColumnName("campaign_id")
            .HasConversion(id => id.Value, value => CampaignId.From(value))
            .IsRequired();

        builder.Property(x => x.StoreId)
            .HasColumnName("store_id")
            .IsRequired();

        builder.Property(x => x.ProductId)
            .HasColumnName("product_id")
            .IsRequired();

        builder.Property(x => x.SlotPosition)
            .HasColumnName("slot_position")
            .IsRequired();

        builder.Property(x => x.SessionId)
            .HasColumnName("session_id")
            .HasMaxLength(AdClick.MaxSessionIdLength)
            .IsRequired();

        builder.Property(x => x.IpHash)
            .HasColumnName("ip_hash")
            .HasMaxLength(AdClick.MaxIpHashLength);

        builder.Property(x => x.Validity)
            .HasColumnName("validity")
            .HasConversion<string>()
            .HasMaxLength(24)
            .IsRequired();

        builder.Property(x => x.InvalidReason)
            .HasColumnName("invalid_reason")
            .HasMaxLength(AdClick.MaxInvalidReasonLength);

        builder.ComplexProperty(x => x.ChargedAmount, money =>
        {
            money.Property(m => m.MinorUnits)
                .HasColumnName("charged_amount_minor_units")
                .IsRequired();

            money.Property(m => m.Currency)
                .HasColumnName("charged_currency")
                .HasMaxLength(3)
                .HasConversion(c => c.Code, code => Currency.FromCode(code).Value)
                .IsRequired();
        });

        builder.Property(x => x.OccurredAt)
            .HasColumnName("occurred_at")
            .IsRequired();

        builder.Property(x => x.SettlementBatchId)
            .HasColumnName("settlement_batch_id");

        builder.Property(x => x.SettledAt)
            .HasColumnName("settled_at");

        builder.HasIndex(
            x => new { x.CampaignId, x.OccurredAt, x.Id },
            "ix_ad_clicks_campaign_occurred_at_id");

        builder.HasIndex(
            x => new { x.CampaignId, x.OccurredAt, x.Id },
            "ix_ad_clicks_unsettled_valid")
            .HasFilter("validity = 'Valid' AND settlement_batch_id IS NULL");
    }
}

internal sealed class ClickDedupKeyConfiguration : IEntityTypeConfiguration<ClickDedupKey>
{
    public void Configure(EntityTypeBuilder<ClickDedupKey> builder)
    {
        builder.ToTable("click_dedup_keys");

        builder.HasKey(x => x.DedupKey);

        builder.Property(x => x.DedupKey)
            .HasColumnName("dedup_key")
            .HasMaxLength(64)
            .ValueGeneratedNever();

        builder.Property(x => x.ExpiresAt)
            .HasColumnName("expires_at")
            .IsRequired();

        builder.HasIndex(x => x.ExpiresAt)
            .HasDatabaseName("ix_click_dedup_keys_expires_at");
    }
}
