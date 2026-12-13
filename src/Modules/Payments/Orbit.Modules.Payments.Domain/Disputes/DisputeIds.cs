using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Disputes;

internal sealed record ChargebackId : StronglyTypedId
{
    private ChargebackId(Guid value)
        : base(value)
    {
    }

    public static ChargebackId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static ChargebackId From(Guid value) => new(value);
}

internal sealed record EvidenceId : StronglyTypedId
{
    private EvidenceId(Guid value)
        : base(value)
    {
    }

    public static EvidenceId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static EvidenceId From(Guid value) => new(value);
}

internal sealed record SupportRefundRequestId : StronglyTypedId
{
    private SupportRefundRequestId(Guid value)
        : base(value)
    {
    }

    public static SupportRefundRequestId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static SupportRefundRequestId From(Guid value) => new(value);
}

internal sealed record SupportRefundAuditEntryId : StronglyTypedId
{
    private SupportRefundAuditEntryId(Guid value)
        : base(value)
    {
    }

    public static SupportRefundAuditEntryId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static SupportRefundAuditEntryId From(Guid value) => new(value);
}
