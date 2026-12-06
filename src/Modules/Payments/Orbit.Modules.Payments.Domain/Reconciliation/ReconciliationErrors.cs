using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.Reconciliation;

internal static class ReconciliationErrors
{
    public static readonly Error InvalidProviderName =
        Error.Validation("Reconciliation.InvalidProviderName", "Provider name is required and must be at most 64 characters.");

    public static readonly Error FutureReportDate =
        Error.Validation("Reconciliation.FutureReportDate", "Reconciliation report date cannot be in the future.");

    public static readonly Error InvalidTransactionId =
        Error.Validation("Reconciliation.InvalidTransactionId", "Provider transaction identifier is required and must be at most 128 characters.");

    public static readonly Error CurrencyMismatch =
        Error.Validation("Reconciliation.CurrencyMismatch", "All settlement items in a reconciliation run must use the run currency.");

    public static readonly Error InvalidAmount =
        Error.Validation("Reconciliation.InvalidAmount", "Settlement item amounts must be greater than zero.");

    public static readonly Error InvalidOperationType =
        Error.Validation("Reconciliation.InvalidOperationType", "Settlement operation type must be Capture or Refund.");

    public static readonly Error ReportNotFound =
        Error.NotFound("Reconciliation.ReportNotFound", "No reconciliation report was found for the requested date and currency.");
}
