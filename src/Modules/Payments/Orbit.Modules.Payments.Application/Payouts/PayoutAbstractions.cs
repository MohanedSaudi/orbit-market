using System.Security.Cryptography;
using System.Text;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Application.Payouts;

internal sealed record VendorPayoutExportCandidate(
    Guid VendorId,
    long AvailableMinorUnits,
    string CurrencyCode,
    string? BankAccountCurrencyCode,
    string? AccountHolderName,
    string? BankName,
    string? Iban,
    string? SwiftBic,
    DateTimeOffset? CoolingOffUntil,
    bool IsPayoutHeld = false);

internal interface IPayoutReadRepository
{
    Task<IReadOnlyList<VendorPayoutExportCandidate>> GetManualPayoutExportCandidatesAsync(
        string currencyCode,
        DateTimeOffset asOfUtc,
        CancellationToken cancellationToken);
}

internal interface IPayoutBatchReadRepository
{
    Task<IReadOnlyList<PayoutBatchDto>> ListBatchesAsync(
        string? status,
        CancellationToken cancellationToken);

    Task<PayoutBatchDto?> GetBatchByIdAsync(
        Guid batchId,
        CancellationToken cancellationToken);
}

internal sealed record PayoutLedgerAccounts(
    LedgerAccountId VendorPayableId,
    LedgerAccountId ProviderClearingId);

internal interface IPayoutLedgerAccountProvider
{
    Task<PayoutLedgerAccounts> GetPayoutAccountsAsync(
        Guid vendorId,
        Currency currency,
        CancellationToken cancellationToken);
}

internal sealed record BankTransferLineRequest(
    PayoutLineId LineId,
    Guid VendorId,
    string LineIdempotencyKey,
    Money Amount,
    string AccountHolderName,
    string BankName,
    string Iban,
    string? SwiftBic);

internal sealed record BankTransferBatchRequest(
    PayoutBatchId BatchId,
    string BatchIdempotencyKey,
    Currency Currency,
    IReadOnlyList<BankTransferLineRequest> Lines);

internal sealed record BankTransferLineResult(
    PayoutLineId LineId,
    bool Accepted,
    string? BankTransferReference,
    string? FailureReason);

internal sealed record BankTransferBatchResult(
    string BatchIdempotencyKey,
    IReadOnlyList<BankTransferLineResult> LineResults);

internal interface IBankTransferGateway
{
    string ProviderName { get; }

    Task<Result<BankTransferBatchResult>> DispatchBatchAsync(
        BankTransferBatchRequest request,
        CancellationToken cancellationToken);
}

internal static class PayoutLedgerKeys
{
    public static string BuildPayoutJournalKey(string lineIdempotencyKey) =>
        BuildBoundedKey("payout:", lineIdempotencyKey);

    public static string BuildPayoutRestoreJournalKey(string lineIdempotencyKey) =>
        BuildBoundedKey("payout-restore:", lineIdempotencyKey);

    private static string BuildBoundedKey(string prefix, string rawKey)
    {
        string candidate = prefix + rawKey.Trim();
        if (candidate.Length <= JournalEntry.MaxIdempotencyKeyLength)
        {
            return candidate;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(candidate));
        return prefix + Convert.ToHexStringLower(hash);
    }
}

internal static class PayoutBatchMapper
{
    public static PayoutBatchDto ToDto(PayoutBatch batch) =>
        new(
            batch.Id.Value,
            batch.IdempotencyKey,
            batch.Currency.Code,
            batch.TotalAmount.MinorUnits,
            batch.Status.ToString(),
            batch.BuiltBy,
            batch.BuiltAt,
            batch.ReviewedBy,
            batch.ReviewedAt,
            batch.ApprovedBy,
            batch.ApprovedAt,
            batch.SendingStartedAt,
            batch.CompletedAt,
            batch.Lines.Select(line => new PayoutLineDto(
                line.Id.Value,
                line.VendorId,
                line.BankAccountId.Value,
                line.MaskedIban,
                line.Amount.MinorUnits,
                line.Amount.Currency.Code,
                line.LineIdempotencyKey,
                line.Status.ToString(),
                line.BankTransferReference,
                line.LedgerJournalEntryId?.Value,
                line.FailureReason,
                line.ProcessedAt)).ToList());

    public static IReadOnlyList<SkippedPayoutVendorDto> ToSkippedDtos(PayoutBatch batch) =>
        batch.SkippedVendors.Select(skipped => new SkippedPayoutVendorDto(
            skipped.VendorId,
            skipped.AvailableBalance.MinorUnits,
            skipped.AvailableBalance.Currency.Code,
            skipped.Reason.ToString())).ToList();
}
