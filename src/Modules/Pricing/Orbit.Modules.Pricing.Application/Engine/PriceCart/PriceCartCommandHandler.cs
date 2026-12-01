using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Domain.Engine;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Application.Engine.PriceCart;

internal sealed class PriceCartCommandHandler(
    IPriceListRepository priceListRepository,
    PricingPolicyOptions policyOptions,
    TimeProvider timeProvider,
    ILogger<PriceCartCommandHandler> logger) : ICommandHandler<PriceCartCommand, PriceSnapshotDto>
{
    public async Task<Result<PriceSnapshotDto>> HandleAsync(
        PriceCartCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PricingTelemetry.ActivitySource.StartActivity("pricing.price_cart");
        activity?.SetTag("orbit.pricing.line_count", request.Lines.Count);

        Result<PricingPolicy> policyResult = PricingPolicy.Create(
            policyOptions.DefaultTaxRate,
            policyOptions.DefaultCommissionRate);
        if (policyResult.IsFailure)
        {
            return Result.Failure<PriceSnapshotDto>(policyResult.Error);
        }

        List<CartLineInput> inputs = new(request.Lines.Count);
        List<SkuId> skuIds = new(request.Lines.Count);
        foreach (PriceCartLineRequestDto line in request.Lines)
        {
            if (line.SkuId == Guid.Empty)
            {
                return Result.Failure<PriceSnapshotDto>(PriceErrors.SkuNotFound);
            }

            SkuId skuId = SkuId.From(line.SkuId);
            inputs.Add(new CartLineInput(skuId, line.Quantity));
            skuIds.Add(skuId);
        }

        IReadOnlyList<PriceList> priceLists = await priceListRepository
            .GetBySkuIdsAsync(skuIds, cancellationToken)
            .ConfigureAwait(false);

        Result<PriceSnapshot> snapshotResult = PricingEngine.PriceCart(
            inputs,
            priceLists,
            policyResult.Value,
            timeProvider);

        if (snapshotResult.IsFailure)
        {
            PricingTelemetry.CartsPriced.Add(
                1,
                new KeyValuePair<string, object?>("outcome", "failure"),
                new KeyValuePair<string, object?>("error_code", snapshotResult.Error.Code));
            PricingTelemetry.CartPricingFailed(logger, snapshotResult.Error.Code, snapshotResult.Error.Description);
            return Result.Failure<PriceSnapshotDto>(snapshotResult.Error);
        }

        PriceSnapshot snapshot = snapshotResult.Value;
        PricingTelemetry.CartsPriced.Add(1, new KeyValuePair<string, object?>("outcome", "success"));
        PricingTelemetry.CartPriced(
            logger,
            snapshot.Id.Value,
            snapshot.Lines.Count,
            snapshot.TotalNet.MinorUnits,
            snapshot.TotalTax.MinorUnits,
            snapshot.TotalShipping.MinorUnits,
            snapshot.GrandTotal.MinorUnits);

        return Result.Success(ToDto(snapshot));
    }

    private static PriceSnapshotDto ToDto(PriceSnapshot snapshot) =>
        new(
            snapshot.Id.Value,
            snapshot.PricedAt,
            snapshot.Currency.Code,
            [
                .. snapshot.Lines.Select(static line => new PriceSnapshotLineDto(
                    line.SkuId.Value,
                    line.StoreId,
                    line.SkuCode,
                    line.Quantity.Value,
                    line.UnitPrice.MinorUnits,
                    line.GrossAmount.MinorUnits,
                    line.DiscountAmount.MinorUnits,
                    line.NetAmount.MinorUnits,
                    line.TaxRate,
                    line.TaxAmount.MinorUnits,
                    line.CommissionRate,
                    line.UnitPrice.Currency.Code)),
            ],
            [
                .. snapshot.VendorShippings.Select(static shipping => new VendorShippingBreakdownDto(
                    shipping.StoreId,
                    shipping.ShippingAmount.MinorUnits,
                    shipping.ShippingAmount.Currency.Code)),
            ],
            snapshot.TotalGross.MinorUnits,
            snapshot.TotalDiscount.MinorUnits,
            snapshot.TotalNet.MinorUnits,
            snapshot.TotalTax.MinorUnits,
            snapshot.TotalShipping.MinorUnits,
            snapshot.GrandTotal.MinorUnits);
}
