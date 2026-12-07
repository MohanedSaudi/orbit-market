using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Pricing.Domain.Promotions;

internal sealed record PromotionId : StronglyTypedId, IComparable<PromotionId>
{
    private PromotionId(Guid value)
        : base(value)
    {
    }

    public static PromotionId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PromotionId From(Guid value) => new(value);

    public int CompareTo(PromotionId? other)
    {
        if (other is null)
        {
            return 1;
        }

        // Big-endian RFC 9562 byte order matches PostgreSQL uuid ORDER BY ASC.
        Span<byte> left = stackalloc byte[16];
        Span<byte> right = stackalloc byte[16];
        Value.TryWriteBytes(left, bigEndian: true, out _);
        other.Value.TryWriteBytes(right, bigEndian: true, out _);
        return left.SequenceCompareTo(right);
    }
}

internal sealed record PromotionBudgetUsageId : StronglyTypedId
{
    private PromotionBudgetUsageId(Guid value)
        : base(value)
    {
    }

    public static PromotionBudgetUsageId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PromotionBudgetUsageId From(Guid value) => new(value);
}

internal sealed record PlatformCampaignId : StronglyTypedId
{
    private PlatformCampaignId(Guid value)
        : base(value)
    {
    }

    public static PlatformCampaignId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PlatformCampaignId From(Guid value) => new(value);
}
