using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Application.Payouts.BuildPayoutBatch;

internal sealed record BuildPayoutBatchCommand(
    string CurrencyCode,
    string IdempotencyKey,
    long? MinimumThresholdMinorUnits = null,
    Guid? BuiltBy = null,
    DateTimeOffset? AsOfUtc = null) : ICommand<BuildPayoutBatchResponse>;

internal sealed record BuildPayoutBatchResponse(
    PayoutBatchDto Batch,
    bool AlreadyExisted,
    IReadOnlyList<SkippedPayoutVendorDto> SkippedVendors);

internal sealed class BuildPayoutBatchCommandValidator : AbstractValidator<BuildPayoutBatchCommand>
{
    public BuildPayoutBatchCommandValidator()
    {
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(PayoutBatch.MaxIdempotencyKeyLength);
        RuleFor(x => x.MinimumThresholdMinorUnits)
            .GreaterThanOrEqualTo(0)
            .When(x => x.MinimumThresholdMinorUnits.HasValue);
        RuleFor(x => x.BuiltBy)
            .NotEqual(Guid.Empty)
            .When(x => x.BuiltBy.HasValue);
    }
}

internal sealed class BuildPayoutBatchCommandHandler(
    IPayoutBatchRepository payoutBatchRepository,
    IPayoutReadRepository payoutReadRepository,
    IBankAccountRepository bankAccountRepository,
    IVendorPayoutHoldRepository payoutHoldRepository,
    IOptions<PayoutOptions> payoutOptions,
    TimeProvider timeProvider,
    ILogger<BuildPayoutBatchCommandHandler> logger)
    : ICommandHandler<BuildPayoutBatchCommand, BuildPayoutBatchResponse>
{
    public async Task<Result<BuildPayoutBatchResponse>> HandleAsync(
        BuildPayoutBatchCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.payouts.build_batch");
        string normalizedKey = request.IdempotencyKey.Trim();
        activity?.SetTag("orbit.payments.payout_batch.idempotency_key", normalizedKey);

        PayoutBatch? existing = await payoutBatchRepository
            .GetByIdempotencyKeyAsync(normalizedKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            activity?.SetTag("orbit.payments.payout_batch.already_existed", true);
            PaymentsApplicationTelemetry.PayoutBatchOperations.Add(
                1,
                new KeyValuePair<string, object?>("operation", "build"),
                new KeyValuePair<string, object?>("outcome", "reused"));
            return Result.Success(new BuildPayoutBatchResponse(
                PayoutBatchMapper.ToDto(existing),
                AlreadyExisted: true,
                SkippedVendors: []));
        }

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Currency currency = currencyResult.Value;
        long thresholdMinorUnits = request.MinimumThresholdMinorUnits
            ?? Math.Max(0, payoutOptions.Value.MinimumPayoutThresholdMinorUnits);
        Result<Money> thresholdResult = Money.FromMinorUnits(thresholdMinorUnits, currency);
        if (thresholdResult.IsFailure)
        {
            return thresholdResult.Error;
        }

        DateTimeOffset asOfUtc = (request.AsOfUtc ?? timeProvider.GetUtcNow()).ToUniversalTime();
        IReadOnlyList<VendorPayoutExportCandidate> rawCandidates = await payoutReadRepository
            .GetManualPayoutExportCandidatesAsync(currency.Code, asOfUtc, cancellationToken)
            .ConfigureAwait(false);

        if (rawCandidates.Count == 0)
        {
            return PayoutErrors.NoEligibleVendors;
        }

        List<Guid> vendorIds = rawCandidates.Select(c => c.VendorId).Distinct().ToList();
        IReadOnlyDictionary<Guid, BankAccount> bankAccounts = await bankAccountRepository
            .GetByVendorIdsAsync(vendorIds, cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyDictionary<Guid, VendorPayoutHold> holds = await payoutHoldRepository
            .GetByVendorIdsAsync(vendorIds, cancellationToken)
            .ConfigureAwait(false);

        List<PayoutCandidate> candidates = new(rawCandidates.Count);
        foreach (VendorPayoutExportCandidate raw in rawCandidates)
        {
            Result<Money> balanceResult = Money.FromMinorUnits(raw.AvailableMinorUnits, currency);
            if (balanceResult.IsFailure)
            {
                return balanceResult.Error;
            }

            bankAccounts.TryGetValue(raw.VendorId, out BankAccount? bankAccount);
            holds.TryGetValue(raw.VendorId, out VendorPayoutHold? hold);
            bool isSuspended = hold?.IsHeld == true || raw.IsPayoutHeld;

            candidates.Add(new PayoutCandidate(raw.VendorId, balanceResult.Value, bankAccount, isSuspended));
        }

        Result<PayoutBatch> buildResult = PayoutBatch.Build(
            normalizedKey,
            currency,
            thresholdResult.Value,
            candidates,
            timeProvider,
            request.BuiltBy);

        if (buildResult.IsFailure)
        {
            return buildResult.Error;
        }

        PayoutBatch batch = buildResult.Value;
        await payoutBatchRepository.AddAsync(batch, cancellationToken).ConfigureAwait(false);

        activity?.SetTag("orbit.payments.payout_batch.id", batch.Id.Value);
        activity?.SetTag("orbit.payments.payout_batch.line_count", batch.Lines.Count);
        activity?.SetTag("orbit.payments.payout_batch.skipped_count", batch.SkippedVendors.Count);

        PaymentsApplicationTelemetry.PayoutBatchOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "build"),
            new KeyValuePair<string, object?>("outcome", "created"));
        PaymentsApplicationTelemetry.PayoutBatchBuilt(
            logger,
            batch.Id.Value,
            batch.IdempotencyKey,
            batch.Currency.Code,
            batch.TotalAmount.MinorUnits,
            batch.Lines.Count,
            batch.SkippedVendors.Count);

        return Result.Success(new BuildPayoutBatchResponse(
            PayoutBatchMapper.ToDto(batch),
            AlreadyExisted: false,
            PayoutBatchMapper.ToSkippedDtos(batch)));
    }
}
