using System.Security.Cryptography;
using System.Text;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Application.Ledger;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PaymentIntents;

internal sealed class PaymentLedgerPoster(
    IPlatformLedgerAccountProvider accountProvider,
    IJournalEntryRepository journalEntryRepository,
    TimeProvider timeProvider,
    IAdLedgerAccountProvider? adAccountProvider = null)
{
    public async Task<Result> PostCaptureAsync(
        PaymentIntent intent,
        Money amount,
        string idempotencyKey,
        string description,
        CancellationToken cancellationToken)
    {
        if (intent.Purpose == PaymentPurpose.AdTopUp)
        {
            if (!intent.StoreId.HasValue || intent.StoreId.Value == Guid.Empty)
            {
                return PaymentErrors.InvalidStoreId;
            }

            if (adAccountProvider is null)
            {
                throw new InvalidOperationException("IAdLedgerAccountProvider must be registered to post AdTopUp captures.");
            }

            AdLedgerAccounts adAccounts = await adAccountProvider
                .GetAdAccountsAsync(intent.StoreId.Value, amount.Currency, cancellationToken)
                .ConfigureAwait(false);

            Result<JournalEntry> adEntry = JournalEntry.Post(
                referenceType: "AdTopUp",
                referenceId: intent.OrderGroupId.ToString("D"),
                idempotencyKey: BuildJournalKey("cap:", idempotencyKey),
                description: description,
                lines:
                [
                    JournalLineInput.Debit(adAccounts.PlatformCashId, amount, "Ad wallet top-up cash received"),
                    JournalLineInput.Credit(adAccounts.AdWalletLiabilityId, amount, "Vendor ad wallet liability credited"),
                ],
                timeProvider: timeProvider);

            if (adEntry.IsFailure)
            {
                return adEntry.Error;
            }

            await journalEntryRepository.AddAsync(adEntry.Value, cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }

        PlatformLedgerAccounts accounts = await accountProvider
            .GetCaptureAndRefundAccountsAsync(amount.Currency, cancellationToken)
            .ConfigureAwait(false);

        Result<JournalEntry> entry = JournalEntry.Post(
            referenceType: "PaymentCapture",
            referenceId: intent.Id.Value.ToString("D"),
            idempotencyKey: BuildJournalKey("cap:", idempotencyKey),
            description: description,
            lines:
            [
                JournalLineInput.Debit(accounts.PlatformCashId, amount, "Gateway cash captured"),
                JournalLineInput.Credit(accounts.EscrowId, amount, "Buyer funds held in escrow"),
            ],
            timeProvider: timeProvider);

        if (entry.IsFailure)
        {
            return entry.Error;
        }

        await journalEntryRepository.AddAsync(entry.Value, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    public async Task<Result> PostRefundAsync(
        PaymentIntent intent,
        Money amount,
        string idempotencyKey,
        string description,
        CancellationToken cancellationToken)
    {
        PlatformLedgerAccounts accounts = await accountProvider
            .GetCaptureAndRefundAccountsAsync(amount.Currency, cancellationToken)
            .ConfigureAwait(false);

        Result<JournalEntry> entry = JournalEntry.Post(
            referenceType: "PaymentRefund",
            referenceId: intent.Id.Value.ToString("D"),
            idempotencyKey: BuildJournalKey("ref:", idempotencyKey),
            description: description,
            lines:
            [
                JournalLineInput.Debit(accounts.EscrowId, amount, "Escrow liability released for refund"),
                JournalLineInput.Credit(accounts.PlatformCashId, amount, "Gateway cash refunded"),
            ],
            timeProvider: timeProvider);

        if (entry.IsFailure)
        {
            return entry.Error;
        }

        await journalEntryRepository.AddAsync(entry.Value, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    private static string BuildJournalKey(string prefix, string rawKey)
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
