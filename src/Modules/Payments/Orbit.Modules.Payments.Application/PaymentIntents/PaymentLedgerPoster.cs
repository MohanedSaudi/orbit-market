using System.Security.Cryptography;
using System.Text;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Ledger;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Application.PaymentIntents;

internal sealed class PaymentLedgerPoster(
    IPlatformLedgerAccountProvider accountProvider,
    IJournalEntryRepository journalEntryRepository,
    TimeProvider timeProvider)
{
    public async Task<Result> PostCaptureAsync(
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
