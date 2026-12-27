using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Pricing.Application.PriceLists.SetPrice;

internal sealed class SetPriceCommandHandler(
    IPriceListRepository priceListRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<SetPriceCommandHandler> logger) : ICommandHandler<SetPriceCommand, SkuPriceDto>
{
    public async Task<Result<SkuPriceDto>> HandleAsync(
        SetPriceCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.set_price");
        activity?.SetTag("orbit.pricing.sku_id", request.SkuId);

        Result<Currency> currencyResult = Currency.FromCode(request.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return Result.Failure<SkuPriceDto>(currencyResult.Error);
        }

        if (currencyResult.Value != Currency.Egp)
        {
            return Result.Failure<SkuPriceDto>(PriceErrors.UnsupportedCurrency);
        }

        Result<Money> priceResult = Money.FromMinorUnits(request.UnitPriceMinorUnits, currencyResult.Value);
        if (priceResult.IsFailure)
        {
            return Result.Failure<SkuPriceDto>(priceResult.Error);
        }

        DateRange? window = null;
        if (request.EffectiveFrom.HasValue && request.EffectiveTo.HasValue)
        {
            Result<DateRange> rangeResult = DateRange.Create(request.EffectiveFrom.Value, request.EffectiveTo.Value);
            if (rangeResult.IsFailure)
            {
                return Result.Failure<SkuPriceDto>(rangeResult.Error);
            }

            window = rangeResult.Value;
        }

        SkuId skuId = SkuId.From(request.SkuId);
        PriceList? priceList = await priceListRepository
            .GetBySkuIdAsync(skuId, cancellationToken)
            .ConfigureAwait(false);

        if (priceList is null)
        {
            return Result.Failure<SkuPriceDto>(PriceErrors.SkuNotFound);
        }

        if (!request.IsAdmin)
        {
            bool isActive = await vendorsApi
                .IsStoreActiveAsync(priceList.StoreId, cancellationToken)
                .ConfigureAwait(false);
            if (!isActive)
            {
                return Result.Failure<SkuPriceDto>(PriceErrors.UnauthorizedStoreAction);
            }

            bool isMember = await vendorsApi
                .IsStoreMemberAsync(priceList.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);

            if (!isMember)
            {
                return Result.Failure<SkuPriceDto>(PriceErrors.UnauthorizedStoreAction);
            }
        }

        Result<PriceEntry> updateResult = priceList.SetPrice(skuId, priceResult.Value, window, timeProvider);
        if (updateResult.IsFailure)
        {
            return Result.Failure<SkuPriceDto>(updateResult.Error);
        }

        PriceEntry entry = updateResult.Value;
        PricingTelemetry.PricesUpdated.Add(1, new KeyValuePair<string, object?>("currency", entry.UnitPrice.Currency.Code));
        PricingTelemetry.PriceUpdated(logger, entry.SkuId.Value, priceList.StoreId, entry.UnitPrice.MinorUnits);

        return Result.Success(ToDto(priceList, entry));
    }

    internal static SkuPriceDto ToDto(PriceList list, PriceEntry entry) =>
        new(
            entry.Id.Value,
            list.Id.Value,
            list.StoreId,
            entry.SkuId.Value,
            entry.SkuCode,
            entry.UnitPrice.MinorUnits,
            entry.UnitPrice.Currency.Code,
            entry.TaxRate,
            entry.IsPriced,
            entry.UpdatedAt);
}
