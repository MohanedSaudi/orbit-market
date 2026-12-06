using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Application.Payouts.ChangeBankDetails;

internal sealed record ChangeBankDetailsCommand(
    Guid VendorId,
    Guid ChangedByUserId,
    string AccountHolderName,
    string BankName,
    string Iban,
    string? SwiftBic,
    string CurrencyCode) : ICommand<ChangeBankDetailsResponse>;

internal sealed record ChangeBankDetailsResponse(
    Guid BankAccountId,
    Guid VendorId,
    string AccountHolderName,
    string BankName,
    string MaskedIban,
    string? SwiftBic,
    string CurrencyCode,
    DateTimeOffset CoolingOffUntil,
    bool IsInCoolingOff,
    DateTimeOffset UpdatedAt);

internal sealed class ChangeBankDetailsCommandValidator : AbstractValidator<ChangeBankDetailsCommand>
{
    public ChangeBankDetailsCommandValidator()
    {
        RuleFor(x => x.VendorId).NotEmpty();
        RuleFor(x => x.ChangedByUserId).NotEmpty();
        RuleFor(x => x.AccountHolderName).NotEmpty().MaximumLength(BankAccount.MaxAccountHolderNameLength);
        RuleFor(x => x.BankName).NotEmpty().MaximumLength(BankAccount.MaxBankNameLength);
        RuleFor(x => x.Iban).NotEmpty().MaximumLength(BankAccount.MaxIbanLength + 12);
        RuleFor(x => x.SwiftBic)
            .MaximumLength(BankAccount.MaxSwiftBicLength)
            .When(x => !string.IsNullOrWhiteSpace(x.SwiftBic));
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
    }
}

internal sealed class ChangeBankDetailsCommandHandler(
    IBankAccountRepository bankAccountRepository,
    IOptions<PayoutOptions> payoutOptions,
    TimeProvider timeProvider,
    ILogger<ChangeBankDetailsCommandHandler> logger)
    : ICommandHandler<ChangeBankDetailsCommand, ChangeBankDetailsResponse>
{
    public async Task<Result<ChangeBankDetailsResponse>> HandleAsync(
        ChangeBankDetailsCommand request,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.payouts.change_bank_details");
        activity?.SetTag("orbit.payments.vendor_id", request.VendorId);

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        TimeSpan coolingOffPeriod = payoutOptions.Value.BankChangeCoolingOffPeriod;
        BankAccount? existing = await bankAccountRepository
            .GetByVendorIdAsync(request.VendorId, cancellationToken)
            .ConfigureAwait(false);

        BankAccount account;
        if (existing is null)
        {
            Result<BankAccount> created = BankAccount.Register(
                request.VendorId,
                request.AccountHolderName,
                request.BankName,
                request.Iban,
                request.SwiftBic,
                currencyResult.Value,
                request.ChangedByUserId,
                coolingOffPeriod,
                timeProvider);

            if (created.IsFailure)
            {
                return created.Error;
            }

            account = created.Value;
            await bankAccountRepository.AddAsync(account, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            Result updated = existing.UpdateDetails(
                request.AccountHolderName,
                request.BankName,
                request.Iban,
                request.SwiftBic,
                currencyResult.Value,
                request.ChangedByUserId,
                coolingOffPeriod,
                timeProvider);

            if (updated.IsFailure)
            {
                return updated.Error;
            }

            account = existing;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string maskedIban = account.GetMaskedIban();
        bool isInCoolingOff = account.IsInCoolingOff(now);

        PaymentsApplicationTelemetry.PaymentOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "change_bank_details"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.BankDetailsChanged(
            logger,
            account.VendorId,
            account.Id.Value,
            maskedIban,
            account.Currency.Code,
            account.CoolingOffUntil);

        return Result.Success(new ChangeBankDetailsResponse(
            account.Id.Value,
            account.VendorId,
            account.AccountHolderName,
            account.BankName,
            maskedIban,
            account.SwiftBic,
            account.Currency.Code,
            account.CoolingOffUntil,
            isInCoolingOff,
            account.UpdatedAt));
    }
}
