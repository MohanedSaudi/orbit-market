using Orbit.BuildingBlocks.Application.Security;

namespace Orbit.Modules.Payments.Application.Payouts;

internal sealed class PayoutOptions
{
    public const string SectionName = "Payments:Payouts";

    /// <summary>
    /// Cooling-off duration in hours applied whenever a vendor registers or changes payout bank details (US-IAM-05).
    /// Using explicit integer hours avoids .NET TimeSpan string parsing ambiguity (e.g., "24:00:00" parsing as 24 days).
    /// </summary>
    public int BankChangeCoolingOffHours { get; set; } = 72;

    public TimeSpan BankChangeCoolingOffPeriod => TimeSpan.FromHours(BankChangeCoolingOffHours);

    public int StepUpMinimumAcr { get; set; } = StepUpMfaPolicies.DefaultMinimumAcr;

    public int StepUpMaxAgeSeconds { get; set; } = StepUpMfaPolicies.DefaultMaxAgeSeconds;

    /// <summary>
    /// Minimum available vendor balance in minor units required for automatic inclusion in a payout batch
    /// (default 10,000 = 100.00 EGP).
    /// </summary>
    public long MinimumPayoutThresholdMinorUnits { get; set; } = 10_000;
}
