using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Commission;

namespace Orbit.Modules.Payments.Application.Commission.SetCategoryCommissionRate;

internal sealed record SetCategoryCommissionRateCommand(
    Guid CategoryId,
    string? CategoryName,
    decimal BaseRate,
    long MinItemFeeMinorUnits,
    string CurrencyCode,
    Guid ActorId) : ICommand<SetCategoryCommissionRateResponse>;

internal sealed record SetCategoryCommissionRateResponse(
    Guid CategoryCommissionRateId,
    Guid CategoryId,
    string? CategoryName,
    decimal BaseRate,
    long MinItemFeeMinorUnits,
    string CurrencyCode,
    DateTimeOffset UpdatedAt);

internal sealed class SetCategoryCommissionRateCommandValidator
    : AbstractValidator<SetCategoryCommissionRateCommand>
{
    public SetCategoryCommissionRateCommandValidator()
    {
        RuleFor(x => x.CategoryId).NotEmpty();
        RuleFor(x => x.CategoryName)
            .MaximumLength(CategoryCommissionRate.MaxCategoryNameLength)
            .When(x => !string.IsNullOrWhiteSpace(x.CategoryName));
        RuleFor(x => x.BaseRate).InclusiveBetween(0m, 1m);
        RuleFor(x => x.MinItemFeeMinorUnits).GreaterThanOrEqualTo(0);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
        RuleFor(x => x.ActorId).NotEmpty();
    }
}

internal sealed class SetCategoryCommissionRateCommandHandler(
    ICategoryCommissionRateRepository categoryRateRepository,
    TimeProvider timeProvider,
    ILogger<SetCategoryCommissionRateCommandHandler> logger)
    : ICommandHandler<SetCategoryCommissionRateCommand, SetCategoryCommissionRateResponse>
{
    public async Task<Result<SetCategoryCommissionRateResponse>> HandleAsync(
        SetCategoryCommissionRateCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.commission.set_category_rate");
        activity?.SetTag("orbit.payments.category_id", request.CategoryId);
        activity?.SetTag("orbit.payments.base_rate", request.BaseRate);

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return currencyResult.Error;
        }

        Result<Money> minFeeResult = Money.FromMinorUnits(request.MinItemFeeMinorUnits, currencyResult.Value);
        if (minFeeResult.IsFailure)
        {
            return minFeeResult.Error;
        }

        CategoryCommissionRate? existing = await categoryRateRepository
            .GetByCategoryIdAsync(request.CategoryId, cancellationToken)
            .ConfigureAwait(false);

        CategoryCommissionRate aggregate;
        string outcome;
        if (existing is null)
        {
            Result<CategoryCommissionRate> created = CategoryCommissionRate.Create(
                request.CategoryId,
                request.CategoryName,
                request.BaseRate,
                minFeeResult.Value,
                request.ActorId,
                timeProvider);
            if (created.IsFailure)
            {
                return created.Error;
            }

            aggregate = created.Value;
            await categoryRateRepository.AddAsync(aggregate, cancellationToken).ConfigureAwait(false);
            outcome = "created";
        }
        else
        {
            Result updated = existing.Update(
                request.BaseRate,
                minFeeResult.Value,
                request.CategoryName,
                request.ActorId,
                timeProvider);
            if (updated.IsFailure)
            {
                return updated.Error;
            }

            aggregate = existing;
            outcome = "updated";
        }

        PaymentsApplicationTelemetry.CommissionOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "set_category_rate"),
            new KeyValuePair<string, object?>("outcome", outcome));
        PaymentsApplicationTelemetry.CategoryCommissionRateSet(
            logger,
            aggregate.CategoryId,
            aggregate.BaseRate,
            aggregate.MinItemFee.MinorUnits,
            aggregate.MinItemFee.Currency.Code,
            request.ActorId);

        return Result.Success(new SetCategoryCommissionRateResponse(
            aggregate.Id.Value,
            aggregate.CategoryId,
            aggregate.CategoryName,
            aggregate.BaseRate,
            aggregate.MinItemFee.MinorUnits,
            aggregate.MinItemFee.Currency.Code,
            aggregate.UpdatedAt));
    }
}
