using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Application.Abstractions;

internal sealed record PlatformLedgerAccounts(
    LedgerAccountId PlatformCashId,
    LedgerAccountId EscrowId);

internal interface IPlatformLedgerAccountProvider
{
    Task<PlatformLedgerAccounts> GetCaptureAndRefundAccountsAsync(
        Currency currency,
        CancellationToken cancellationToken);
}
