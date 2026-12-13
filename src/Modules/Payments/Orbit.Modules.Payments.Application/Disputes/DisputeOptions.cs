using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Application.Disputes;

internal sealed class DisputeOptions
{
    public const string SectionName = "Payments:Disputes";

    /// <summary>Default support agent refund limit in minor units (500.00 EGP = 50,000 piastres).</summary>
    public long DefaultAgentRefundLimitMinorUnits { get; set; } = 50_000;

    /// <summary>Optional per-currency policy limits in ISO-4217 minor units (e.g., EGP, SAR, KWD).</summary>
    public Dictionary<string, long> AgentRefundLimitMinorUnitsByCurrency { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Money ResolveAgentLimit(Currency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);

        long minorUnits = AgentRefundLimitMinorUnitsByCurrency.TryGetValue(currency.Code, out long configured)
            ? configured
            : DefaultAgentRefundLimitMinorUnits;

        long safeMinorUnits = Math.Max(0L, minorUnits);
        return Money.FromMinorUnits(safeMinorUnits, currency).Value;
    }
}
