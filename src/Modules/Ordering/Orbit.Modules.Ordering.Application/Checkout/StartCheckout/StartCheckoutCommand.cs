using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Ordering.Domain.Carts;
using Orbit.Modules.Ordering.Domain.Checkout;
using Orbit.Modules.Ordering.Domain.Orders;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Ordering.Application.Checkout.StartCheckout;

internal sealed record StartCheckoutAddressInput(
    string RecipientName,
    string Phone,
    string Line1,
    string? Line2,
    string City,
    string GovernorateCode,
    string? PostalCode = null,
    string CountryCode = "EG");

internal sealed record StartCheckoutCommand(
    Guid BuyerId,
    bool? EmailVerifiedClaim,
    string IdempotencyKey,
    string PaymentMethod,
    StartCheckoutAddressInput ShippingAddress,
    string? CouponCode = null) : ICommand<StartCheckoutResponse>, IIdempotentCommand
{
    public string IdempotencyScope => $"ordering:checkout:{BuyerId:N}";
}

internal sealed record StartCheckoutResponse(
    Guid OrderGroupId,
    string Step,
    long GrandTotalMinorUnits,
    string CurrencyCode,
    Guid PaymentIntentId,
    string CaptureMode,
    string? ClientToken,
    string? RedirectUrl,
    DateTimeOffset ExpiresAt);

internal sealed class StartCheckoutCommandValidator : AbstractValidator<StartCheckoutCommand>
{
    public StartCheckoutCommandValidator()
    {
        RuleFor(x => x.BuyerId).NotEmpty();
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(128);
        RuleFor(x => x.PaymentMethod).NotEmpty().MaximumLength(32);
        RuleFor(x => x.CouponCode).MaximumLength(64).When(x => !string.IsNullOrWhiteSpace(x.CouponCode));
        RuleFor(x => x.ShippingAddress).NotNull();
        When(x => x.ShippingAddress is not null, () =>
        {
            RuleFor(x => x.ShippingAddress.RecipientName).NotEmpty().MaximumLength(Address.MaxRecipientNameLength);
            RuleFor(x => x.ShippingAddress.Phone).NotEmpty().MaximumLength(Address.MaxPhoneLength);
            RuleFor(x => x.ShippingAddress.Line1).NotEmpty().MaximumLength(Address.MaxStreetLineLength);
            RuleFor(x => x.ShippingAddress.Line2).MaximumLength(Address.MaxStreetLineLength)
                .When(x => !string.IsNullOrWhiteSpace(x.ShippingAddress.Line2));
            RuleFor(x => x.ShippingAddress.City).NotEmpty().MaximumLength(Address.MaxCityLength);
            RuleFor(x => x.ShippingAddress.GovernorateCode).NotEmpty().MaximumLength(Address.MaxGovernorateCodeLength);
            RuleFor(x => x.ShippingAddress.PostalCode).MaximumLength(Address.MaxPostalCodeLength)
                .When(x => !string.IsNullOrWhiteSpace(x.ShippingAddress.PostalCode));
            RuleFor(x => x.ShippingAddress.CountryCode).NotEmpty().Length(2);
        });
    }
}

internal sealed class StartCheckoutCommandHandler(
    ICartRepository cartRepository,
    IOrderGroupRepository orderGroupRepository,
    IIdentityCheckoutGateway identityGateway,
    IPricingCheckoutGateway pricingGateway,
    IInventoryCheckoutGateway inventoryGateway,
    IPaymentsCheckoutGateway paymentsGateway,
    TimeProvider timeProvider,
    ILogger<StartCheckoutCommandHandler> logger,
    IVendorStoreStatusRepository? vendorStoreStatusRepository = null)
    : ICommandHandler<StartCheckoutCommand, StartCheckoutResponse>
{
    public async Task<Result<StartCheckoutResponse>> HandleAsync(
        StartCheckoutCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = CheckoutTelemetry.ActivitySource.StartActivity("ordering.checkout.start");
        activity?.SetTag("orbit.ordering.payment_method", request.PaymentMethod);

        Result emailCheck = await EnsureEmailVerifiedAsync(request, cancellationToken).ConfigureAwait(false);
        if (emailCheck.IsFailure)
        {
            return Result.Failure<StartCheckoutResponse>(emailCheck.Error);
        }

        Cart? cart = await cartRepository
            .GetActiveByBuyerIdAsync(request.BuyerId, cancellationToken)
            .ConfigureAwait(false);
        if (cart is null || cart.IsExpired(timeProvider))
        {
            return Result.Failure<StartCheckoutResponse>(CheckoutErrors.CartNotFound);
        }

        if (cart.Items.Count == 0)
        {
            return Result.Failure<StartCheckoutResponse>(CheckoutErrors.CartEmpty);
        }

        Result<Address> addressResult = Address.Create(
            request.ShippingAddress.RecipientName,
            request.ShippingAddress.Phone,
            request.ShippingAddress.Line1,
            request.ShippingAddress.Line2,
            request.ShippingAddress.City,
            request.ShippingAddress.GovernorateCode,
            request.ShippingAddress.PostalCode,
            request.ShippingAddress.CountryCode);
        if (addressResult.IsFailure)
        {
            return Result.Failure<StartCheckoutResponse>(addressResult.Error);
        }

        PriceCartLineRequestDto[] priceLines =
        [
            .. cart.Items.Select(item => new PriceCartLineRequestDto(item.SkuId, item.Quantity.Value)),
        ];
        Result<PriceCartResultDto> priceCall = await pricingGateway
            .PriceCartAsync(
                new PriceCartRequestDto(
                    cart.Id.Value,
                    request.BuyerId,
                    priceLines,
                    addressResult.Value.GovernorateCode,
                    request.CouponCode),
                cancellationToken)
            .ConfigureAwait(false);
        if (priceCall.IsFailure)
        {
            return Result.Failure<StartCheckoutResponse>(priceCall.Error);
        }

        if (!priceCall.Value.Succeeded || priceCall.Value.Snapshot is null)
        {
            return Result.Failure<StartCheckoutResponse>(
                CheckoutErrors.PricingFailed(
                    priceCall.Value.ErrorCode,
                    priceCall.Value.ErrorDescription,
                    priceCall.Value.ErrorType));
        }

        PriceSnapshotDto snapshot = priceCall.Value.Snapshot;
        if (vendorStoreStatusRepository is not null)
        {
            Guid[] storeIds = [.. snapshot.Lines.Select(static l => l.StoreId).Distinct()];
            IReadOnlyList<Guid> suspendedStores = await vendorStoreStatusRepository
                .GetSuspendedStoreIdsAsync(storeIds, cancellationToken)
                .ConfigureAwait(false);
            if (suspendedStores.Count > 0)
            {
                return Result.Failure<StartCheckoutResponse>(CheckoutErrors.VendorSuspended(suspendedStores[0]));
            }
        }

        Result<Currency> currencyResult = Currency.FromCode(snapshot.CurrencyCode);
        if (currencyResult.IsFailure)
        {
            return Result.Failure<StartCheckoutResponse>(currencyResult.Error);
        }

        Result<Money> grandTotalResult = Money.FromMinorUnits(snapshot.GrandTotalMinorUnits, currencyResult.Value);
        if (grandTotalResult.IsFailure)
        {
            return Result.Failure<StartCheckoutResponse>(grandTotalResult.Error);
        }

        Result<OrderGroup> groupResult = OrderGroup.Start(
            request.BuyerId,
            cart.Id,
            addressResult.Value,
            request.IdempotencyKey,
            currencyResult.Value,
            timeProvider);
        if (groupResult.IsFailure)
        {
            return Result.Failure<StartCheckoutResponse>(groupResult.Error);
        }

        OrderGroup orderGroup = groupResult.Value;
        activity?.SetTag("orbit.ordering.order_group_id", orderGroup.Id.Value);

        CheckoutPricingSnapshot frozenSnapshot = ToFrozenSnapshot(snapshot);
        Result recordPriceResult = orderGroup.RecordPricing(
            PriceSnapshotId.From(snapshot.SnapshotId),
            grandTotalResult.Value,
            snapshot.AppliedCouponCode ?? request.CouponCode,
            timeProvider,
            frozenSnapshot);
        if (recordPriceResult.IsFailure)
        {
            return Result.Failure<StartCheckoutResponse>(recordPriceResult.Error);
        }

        ReserveStockLineRequestDto[] reserveLines =
        [
            .. cart.Items.Select(item => new ReserveStockLineRequestDto(item.SkuId, item.Quantity.Value)),
        ];
        Result<ReserveStockResultDto> reserveCall = await inventoryGateway
            .ReserveStockAsync(
                new ReserveStockRequestDto(orderGroup.Id.Value, request.BuyerId, reserveLines),
                cancellationToken)
            .ConfigureAwait(false);
        if (reserveCall.IsFailure)
        {
            return Result.Failure<StartCheckoutResponse>(reserveCall.Error);
        }

        if (!reserveCall.Value.Succeeded || !reserveCall.Value.ReservationId.HasValue)
        {
            return Result.Failure<StartCheckoutResponse>(
                CheckoutErrors.StockReservationFailed(reserveCall.Value.ErrorCode, reserveCall.Value.ErrorDescription));
        }

        Guid reservationId = reserveCall.Value.ReservationId.Value;
        Result recordStockResult = orderGroup.RecordStockReserved([reservationId], timeProvider);
        if (recordStockResult.IsFailure)
        {
            await ReleaseReservationBestEffortAsync(orderGroup.Id.Value, reservationId, cancellationToken).ConfigureAwait(false);
            return Result.Failure<StartCheckoutResponse>(recordStockResult.Error);
        }

        Result<InitiatePaymentResultDto> paymentCall;
        try
        {
            paymentCall = await paymentsGateway
                .InitiatePaymentAsync(
                    new InitiatePaymentRequestDto(
                        orderGroup.Id.Value,
                        request.BuyerId,
                        snapshot.GrandTotalMinorUnits,
                        snapshot.CurrencyCode,
                        request.PaymentMethod.Trim(),
                        $"checkout-pay:{orderGroup.Id.Value:N}"),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await ReleaseReservationBestEffortAsync(orderGroup.Id.Value, reservationId, CancellationToken.None, ex)
                .ConfigureAwait(false);
            throw;
        }

        if (paymentCall.IsFailure)
        {
            await ReleaseReservationBestEffortAsync(orderGroup.Id.Value, reservationId, CancellationToken.None)
                .ConfigureAwait(false);
            return Result.Failure<StartCheckoutResponse>(paymentCall.Error);
        }

        if (!paymentCall.Value.Succeeded || !paymentCall.Value.PaymentIntentId.HasValue)
        {
            await ReleaseReservationBestEffortAsync(orderGroup.Id.Value, reservationId, CancellationToken.None)
                .ConfigureAwait(false);
            return Result.Failure<StartCheckoutResponse>(
                CheckoutErrors.PaymentInitiationFailed(paymentCall.Value.ErrorCode, paymentCall.Value.ErrorDescription));
        }

        Guid paymentIntentId = paymentCall.Value.PaymentIntentId.Value;
        Result recordPayResult = orderGroup.RecordPaymentInitiated(paymentIntentId, timeProvider);
        if (recordPayResult.IsFailure)
        {
            await ReleaseReservationBestEffortAsync(orderGroup.Id.Value, reservationId, CancellationToken.None)
                .ConfigureAwait(false);
            return Result.Failure<StartCheckoutResponse>(recordPayResult.Error);
        }

        await orderGroupRepository.AddAsync(orderGroup, cancellationToken).ConfigureAwait(false);

        int vendorCount = frozenSnapshot.Lines.Select(line => line.StoreId).Distinct().Count();
        CheckoutTelemetry.CheckoutStartedCounter.Add(
            1,
            new KeyValuePair<string, object?>("payment_method", request.PaymentMethod.Trim()),
            new KeyValuePair<string, object?>("currency", snapshot.CurrencyCode));
        CheckoutTelemetry.CheckoutStarted(logger, orderGroup.Id.Value, paymentIntentId, vendorCount);

        return Result.Success(new StartCheckoutResponse(
            orderGroup.Id.Value,
            orderGroup.Step.ToString(),
            orderGroup.GrandTotal.MinorUnits,
            orderGroup.Currency.Code,
            paymentIntentId,
            paymentCall.Value.CaptureMode ?? "AuthThenCapture",
            paymentCall.Value.ClientToken,
            paymentCall.Value.RedirectUrl,
            orderGroup.ExpiresAt));
    }

    private async Task<Result> EnsureEmailVerifiedAsync(
        StartCheckoutCommand request,
        CancellationToken cancellationToken)
    {
        if (request.EmailVerifiedClaim == true)
        {
            return Result.Success();
        }

        Result<bool> verified = await identityGateway
            .IsEmailVerifiedAsync(request.BuyerId, cancellationToken)
            .ConfigureAwait(false);
        if (verified.IsFailure)
        {
            return Result.Failure(verified.Error);
        }

        if (!verified.Value)
        {
            CheckoutTelemetry.EmailNotVerified(logger, request.BuyerId);
            return Result.Failure(CheckoutErrors.EmailNotVerified);
        }

        return Result.Success();
    }

    private async Task ReleaseReservationBestEffortAsync(
        Guid orderGroupId,
        Guid reservationId,
        CancellationToken cancellationToken,
        Exception? triggeringException = null)
    {
        CheckoutTelemetry.CompensatingFailedPaymentInit(logger, orderGroupId, reservationId);
        try
        {
            Result<ReservationOperationResultDto> release = await inventoryGateway
                .ReleaseReservationAsync(reservationId, "PaymentInitiationFailed", cancellationToken)
                .ConfigureAwait(false);
            if (release.IsFailure || !release.Value.Succeeded)
            {
                CheckoutTelemetry.SyncCompensationReleaseFailed(logger, orderGroupId, reservationId, triggeringException);
            }
        }
        catch (Exception releaseEx)
        {
            CheckoutTelemetry.SyncCompensationReleaseFailed(logger, orderGroupId, reservationId, releaseEx);
        }
    }

    private static CheckoutPricingSnapshot ToFrozenSnapshot(PriceSnapshotDto dto) =>
        new(
            dto.PricedAt,
            dto.CurrencyCode,
            [
                .. dto.Lines.Select(l => new CheckoutSnapshotLine(
                    l.SkuId,
                    l.StoreId,
                    l.SkuCode,
                    l.Quantity,
                    l.UnitPriceMinorUnits,
                    l.GrossAmountMinorUnits,
                    l.DiscountAmountMinorUnits,
                    l.NetAmountMinorUnits,
                    l.TaxRate,
                    l.TaxAmountMinorUnits,
                    l.CommissionRate,
                    l.CurrencyCode)),
            ],
            [
                .. dto.VendorShippings.Select(s => new CheckoutVendorShipping(
                    s.StoreId,
                    s.ShippingAmountMinorUnits,
                    s.CurrencyCode)),
            ],
            dto.AppliedCouponId,
            dto.AppliedCouponCode,
            dto.AppliedCouponDiscountMinorUnits,
            dto.AppliedPromotions is null || dto.AppliedPromotions.Count == 0
                ? null
                : [.. dto.AppliedPromotions.Select(static p => new CheckoutAppliedPromotion(
                    p.PromotionId,
                    p.StoreId,
                    p.Name,
                    p.DiscountAmountMinorUnits,
                    p.CurrencyCode))]);
}
