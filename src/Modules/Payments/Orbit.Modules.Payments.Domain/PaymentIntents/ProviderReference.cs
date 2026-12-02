using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Domain.PaymentIntents;

internal sealed record ProviderReference
{
    public const int MaxProviderNameLength = 64;
    public const int MaxTransactionIdLength = 128;

    private ProviderReference(string providerName, string transactionId)
    {
        ProviderName = providerName;
        TransactionId = transactionId;
    }

    public string ProviderName { get; }

    public string TransactionId { get; }

    public static Result<ProviderReference> Create(string? providerName, string? transactionId)
    {
        string normalizedProvider = providerName?.Trim() ?? string.Empty;
        string normalizedTxId = transactionId?.Trim() ?? string.Empty;

        if (normalizedProvider.Length == 0 || normalizedProvider.Length > MaxProviderNameLength
            || normalizedTxId.Length == 0 || normalizedTxId.Length > MaxTransactionIdLength)
        {
            return PaymentErrors.InvalidProviderReference;
        }

        return Result.Success(new ProviderReference(normalizedProvider, normalizedTxId));
    }
}
