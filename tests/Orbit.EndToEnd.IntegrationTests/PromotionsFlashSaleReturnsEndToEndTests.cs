using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.EndToEnd.IntegrationTests.Fixtures;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Ordering.Infrastructure.Jobs;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.EndToEnd.IntegrationTests;

[Collection(OrderToEscrowEndToEndSuite.Name)]
[Trait("Category", "Integration")]
public sealed class PromotionsFlashSaleReturnsEndToEndTests(OrderToEscrowEndToEndFixture fixture)
{
    private static readonly object CairoAddress = new { recipientName = "Salma Nabil", phone = "+201001234567", line1 = "22 Zamalek St", city = "Cairo", governorateCode = "EG-C", postalCode = "11211", countryCode = "EG" };

    [Fact]
    public async Task FlashSaleContention_EnforcesPerBuyerLimitOfTwoAndPreventsOversellAcrossShardedBuckets()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(ct);
        Guid vendorUser = Guid.CreateVersion7(), buyer1 = Guid.CreateVersion7(), greedyBuyer = Guid.CreateVersion7();
        Guid storeId = await fixture.CreateApprovedStoreAsync(vendorUser, "Flash Deals Egypt", ct);
        Guid skuId = await fixture.PublishStockAndPriceSkuAsync(vendorUser, storeId, "SKU-FLASH-01", 20, 10_000, ct);
        StockItemDto stock = (await QueryAsync(sp => sp.GetRequiredService<IInventoryApi>().GetStockAsync(skuId, ct)))!;
        DateTimeOffset now = fixture.Clock.GetUtcNow();

        await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/inventory/flash-sales", vendorUser, new { stockItemId = stock.StockItemId, maxPerBuyer = 2, totalAllocated = 8, bucketCount = 4, startsAt = now.AddMinutes(-1), endsAt = now.AddHours(1) }, HttpStatusCode.Created, ct: ct);

        // Buyer 1 buys 2 units, then 3rd unit is rejected with FlashSale.PurchaseLimitExceeded (US-INV-03).
        await AddCartItemsAsync(buyer1, storeId, ct, (skuId, 2));
        JsonElement firstCheckout = await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/ordering/checkout", buyer1, new { paymentMethod = "Card", shippingAddress = CairoAddress }, HttpStatusCode.Accepted, idempotencyKey: "flash-b1-1", ct: ct);
        await fixture.PostPaymobWebhookAsync("pm-flash-b1", "authorized", firstCheckout.GetProperty("paymentIntentId").GetGuid(), "tx-flash-b1", 25_000, ct);
        await fixture.WaitForBuyerOrdersAsync(buyer1, 1, ct);

        await AddCartItemsAsync(buyer1, storeId, ct, (skuId, 1));
        (HttpStatusCode thirdStatus, _, string thirdRaw) = await fixture.SendJsonWithStatusAsync(HttpMethod.Post, "/api/v1/ordering/checkout", buyer1, new { paymentMethod = "Card", shippingAddress = CairoAddress }, idempotencyKey: "flash-b1-3rd", ct: ct);
        Assert.Equal(HttpStatusCode.Conflict, thirdStatus);
        Assert.Contains("FlashSale.PurchaseLimitExceeded", thirdRaw, StringComparison.Ordinal);

        await AddCartItemsAsync(greedyBuyer, storeId, ct, (skuId, 3));
        (HttpStatusCode greedyStatus, _, string greedyRaw) = await fixture.SendJsonWithStatusAsync(HttpMethod.Post, "/api/v1/ordering/checkout", greedyBuyer, new { paymentMethod = "Card", shippingAddress = CairoAddress }, idempotencyKey: "flash-greedy", ct: ct);
        Assert.Equal(HttpStatusCode.Conflict, greedyStatus);
        Assert.Contains("FlashSale.PurchaseLimitExceeded", greedyRaw, StringComparison.Ordinal);

        // 10 distinct buyers race concurrently for the remaining 6 units across 4 buckets -> exact 6 accepted, 4 OOS.
        Guid[] racers = [.. Enumerable.Range(0, 10).Select(_ => Guid.CreateVersion7())];
        foreach (Guid racer in racers) { await AddCartItemsAsync(racer, storeId, ct, (skuId, 1)); }
        (HttpStatusCode StatusCode, JsonElement Body, string Raw)[] raceResults = await Task.WhenAll(
            racers.Select((racer, idx) => fixture.SendJsonWithStatusAsync(HttpMethod.Post, "/api/v1/ordering/checkout", racer, new { paymentMethod = "Card", shippingAddress = CairoAddress }, idempotencyKey: $"flash-race-{idx}", ct: ct)));

        Assert.Equal(6, raceResults.Count(r => r.StatusCode == HttpStatusCode.Accepted));
        Assert.Equal(4, raceResults.Count(r => r.StatusCode == HttpStatusCode.Conflict && r.Raw.Contains("Stock.InsufficientStock", StringComparison.Ordinal)));

        JsonElement[] buckets = [.. (await fixture.SendJsonAsync(HttpMethod.Get, $"/api/v1/inventory/flash-sales/{skuId:D}", vendorUser, ct: ct)).GetProperty("buckets").EnumerateArray()];
        Assert.Equal(0, buckets.Sum(b => b.GetProperty("available").GetInt32()));
        Assert.Equal(8, buckets.Sum(b => b.GetProperty("reserved").GetInt32() + b.GetProperty("committed").GetInt32()));
        Assert.Equal(0, await fixture.CountUnprocessedOrQuarantinedOutboxRowsAsync(ct));
    }

    [Fact]
    public async Task PartialLineCancellation_ReleasesCancelledSkuStockAndCapturesOnlyRemainingTwoLines()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(ct);
        Guid buyerId = Guid.CreateVersion7(), vendorUser = Guid.CreateVersion7();
        Guid storeId = await fixture.CreateApprovedStoreAsync(vendorUser, "Delta Appliances", ct);
        Guid sku1 = await fixture.PublishStockAndPriceSkuAsync(vendorUser, storeId, "SKU-PART-1", 10, 10_000, ct);
        Guid sku2 = await fixture.PublishStockAndPriceSkuAsync(vendorUser, storeId, "SKU-PART-2", 10, 15_000, ct);
        Guid sku3 = await fixture.PublishStockAndPriceSkuAsync(vendorUser, storeId, "SKU-PART-3", 10, 20_000, ct);

        await AddCartItemsAsync(buyerId, storeId, ct, (sku1, 1), (sku2, 1), (sku3, 1));
        (Guid subOrderId, _, Guid paymentIntentId) = await PlaceConfirmedOrderAsync(buyerId, vendorUser, 50_000, "partial-cancel-1", null, 1, ct);

        // Vendor cancels line 2 (15_000) -> remaining 2 lines + shipping = 35_000 proceed (US-ORD-04).
        Guid line2Id = (await QueryAsync(sp => sp.GetRequiredService<IOrderingApi>().GetSubOrderSummaryAsync(subOrderId, ct)))!.Lines.Single(l => l.SkuId == sku2).OrderLineId;
        JsonElement cancelled = await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderId:D}/lines/{line2Id:D}/cancel", vendorUser, new { reason = "Out of stock" }, ct: ct);
        Assert.Equal(30_000, cancelled.GetProperty("remainingSubtotalMinorUnits").GetInt64());
        Assert.Equal(35_000, cancelled.GetProperty("remainingTotalMinorUnits").GetInt64());

        await fixture.WaitUntilAsync(async () => await QueryAsync(sp => sp.GetRequiredService<IInventoryApi>().GetStockAsync(sku2, ct)) is { Available: 10, Reserved: 0 }, ct);
        Assert.Equal(9, (await QueryAsync(sp => sp.GetRequiredService<IInventoryApi>().GetStockAsync(sku1, ct)))?.Available);
        Assert.Equal(9, (await QueryAsync(sp => sp.GetRequiredService<IInventoryApi>().GetStockAsync(sku3, ct)))?.Available);

        await ShipAndDeliverAsync(vendorUser, subOrderId, paymentIntentId, "BOSTA", "PartiallyCaptured", "bosta-part-del", ct);
        Assert.Equal(35_000, (await QueryAsync(sp => sp.GetRequiredService<IPaymentsApi>().GetPaymentIntentAsync(paymentIntentId, ct)))?.CapturedAmountMinorUnits);

        fixture.Clock.Advance(TimeSpan.FromDays(14));
        Assert.Equal(1, (await fixture.Services.GetRequiredService<CloseReturnWindowsJob>().ExecuteAsync(ct)).TotalClosed);
        await fixture.WaitUntilAsync(async () => await QueryAsync(sp => sp.GetRequiredService<IPaymentsApi>().GetVendorBalanceAsync(storeId, "EGP", ct)) is { AvailableMinorUnits: 32_000 }, ct);

        TrialBalanceDto tb = await QueryAsync(sp => sp.GetRequiredService<IPaymentsApi>().GetTrialBalanceAsync(fixture.Clock.GetUtcNow(), "EGP", ct));
        Assert.Equal(70_000, tb.TotalDebitsMinorUnits);
        Assert.Equal(tb.TotalDebitsMinorUnits, tb.TotalCreditsMinorUnits);
        Assert.Contains(tb.Lines, l => l.AccountCode == "REVENUE:COMMISSION:EGP" && l.TotalCreditsMinorUnits == 3_000);
        Assert.Equal(0, await fixture.CountUnprocessedOrQuarantinedOutboxRowsAsync(ct));
    }

    [Fact]
    public async Task ReturnInspectionAndRefund_RestocksGoodQuarantinesDamagedAndPreventsDoubleRefund()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(ct);
        Guid buyerGood = Guid.CreateVersion7(), buyerDmg = Guid.CreateVersion7(), vendorUser = Guid.CreateVersion7();
        Guid storeId = await fixture.CreateApprovedStoreAsync(vendorUser, "Giza Living", ct);
        Guid skuGood = await fixture.PublishStockAndPriceSkuAsync(vendorUser, storeId, "SKU-RET-GOOD", 10, 10_000, ct);
        Guid skuDamaged = await fixture.PublishStockAndPriceSkuAsync(vendorUser, storeId, "SKU-RET-DMG", 10, 12_000, ct);

        await AddCartItemsAsync(buyerGood, storeId, ct, (skuGood, 2));
        (Guid subOrderGood, Guid ogGood, Guid payGood) = await PlaceConfirmedOrderAsync(buyerGood, vendorUser, 25_000, "ret-good", null, 1, ct);
        await ShipAndDeliverAsync(vendorUser, subOrderGood, payGood, "ARAMEX", "Captured", "del-ret-good", ct);

        await AddCartItemsAsync(buyerDmg, storeId, ct, (skuDamaged, 1));
        (Guid subOrderDmg, _, Guid payDmg) = await PlaceConfirmedOrderAsync(buyerDmg, vendorUser, 17_000, "ret-dmg", null, 2, ct);
        await ShipAndDeliverAsync(vendorUser, subOrderDmg, payDmg, "ARAMEX", "Captured", "del-ret-dmg", ct);

        // 1. Good return: Request -> Approve -> Auto-booked BOSTA return -> Receive -> Good inspection restocks & exact 1 refund.
        (Guid returnGoodId, Guid returnShipGood) = await RequestApproveReceiveReturnAsync(buyerGood, vendorUser, subOrderGood, payGood, "ChangedMind", "scan-good-1", ct);
        await fixture.WaitForSubOrdersStatusAsync([subOrderGood], "Returned", ct);
        StockItemDto goodStock = (await QueryAsync(sp => sp.GetRequiredService<IInventoryApi>().GetStockAsync(skuGood, ct)))!;
        Assert.Equal(8, goodStock.Available);
        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/inventory/returns/{subOrderGood:D}/inspect", vendorUser, new { stockItemId = goodStock.StockItemId, quantity = 2, condition = "Good", notes = "Mint" }, ct: ct);
        Assert.Equal(10, (await QueryAsync(sp => sp.GetRequiredService<IInventoryApi>().GetStockAsync(skuGood, ct)))?.Available);

        // Zero double-refund proof (AR-01): manual /complete returns 409; duplicate ReturnReceived + ReturnCompleted replay post zero extra refunds.
        (HttpStatusCode manualCompleteStatus, _, _) = await fixture.SendJsonWithStatusAsync(HttpMethod.Post, $"/api/v1/ordering/returns/{returnGoodId:D}/complete", vendorUser, new { resolutionNote = "Duplicate" }, ct: ct);
        Assert.Equal(HttpStatusCode.Conflict, manualCompleteStatus);

        Guid dupRecvId = Guid.CreateVersion7(), dupCompId = Guid.CreateVersion7();
        await fixture.PublishIntegrationEventAsync("fulfillment", FulfillmentEventTypes.ReturnReceived, dupRecvId, returnShipGood, new ReturnReceivedIntegrationEvent(dupRecvId, fixture.Clock.GetUtcNow(), returnShipGood, subOrderGood, storeId, fixture.Clock.GetUtcNow()), ct);
        await fixture.PublishIntegrationEventAsync("ordering", OrderingEventTypes.ReturnCompleted, dupCompId, returnGoodId, new ReturnCompletedIntegrationEvent(dupCompId, fixture.Clock.GetUtcNow(), returnGoodId, subOrderGood, ogGood, buyerGood, storeId, "ChangedMind", 25_000, "EGP", "Replay"), ct);
        await fixture.WaitForInboxMessageAsync("ordering", dupRecvId, ct);
        await fixture.WaitForInboxMessageAsync("payments", dupCompId, ct);
        Assert.Equal(25_000, (await QueryAsync(sp => sp.GetRequiredService<IPaymentsApi>().GetPaymentIntentAsync(payGood, ct)))?.RefundedAmountMinorUnits);
        Assert.Equal(1, await fixture.QueryScalarAsync<int>("SELECT COUNT(*) FROM payments.journal_entries WHERE reference_type = 'PaymentRefund' AND reference_id = @RefId;", new { RefId = payGood.ToString("D") }, ct));

        // 2. Damaged return: Damaged inspection quarantines stock without restocking available units.
        await RequestApproveReceiveReturnAsync(buyerDmg, vendorUser, subOrderDmg, payDmg, "Defective", "scan-dmg-1", ct);
        StockItemDto dmgStock = (await QueryAsync(sp => sp.GetRequiredService<IInventoryApi>().GetStockAsync(skuDamaged, ct)))!;
        JsonElement dmgInspect = await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/inventory/returns/{subOrderDmg:D}/inspect", vendorUser, new { stockItemId = dmgStock.StockItemId, quantity = 1, condition = "Damaged", notes = "Cracked" }, ct: ct);
        Assert.Equal("MarkedDamaged", dmgInspect.GetProperty("status").GetString());
        Assert.Equal(9, (await QueryAsync(sp => sp.GetRequiredService<IInventoryApi>().GetStockAsync(skuDamaged, ct)))?.Available);
        Assert.Equal(1, await fixture.QueryScalarAsync<int>("SELECT COALESCE(SUM(quantity), 0)::int FROM inventory.damaged_stock WHERE store_id = @StoreId AND sub_order_id = @SubOrderId;", new { StoreId = storeId, SubOrderId = subOrderDmg }, ct));
        Assert.Equal(0, await fixture.CountUnprocessedOrQuarantinedOutboxRowsAsync(ct));
    }

    [Fact]
    public async Task DiscountedLineReturnAfterEscrowRelease_VerifiesNetRefundCommissionClawbackAndNegativeVendorReceivable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(ct);
        Guid buyerId = Guid.CreateVersion7(), vendorUser = Guid.CreateVersion7();
        Guid storeId = await fixture.CreateApprovedStoreAsync(vendorUser, "Maadi Fashion", ct);
        Guid sku1 = await fixture.PublishStockAndPriceSkuAsync(vendorUser, storeId, "SKU-CPN-1", 10, 40_000, ct);
        Guid sku2 = await fixture.PublishStockAndPriceSkuAsync(vendorUser, storeId, "SKU-CPN-2", 10, 30_000, ct);

        // 25% coupon -> Line1: 40_000-10_000=30_000 net; Line2: 30_000-7_500=22_500 net; +5_000 ship = 57_500 total (US-PRC-06).
        DateTimeOffset now = fixture.Clock.GetUtcNow();
        JsonElement coupon = await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/pricing/coupons", vendorUser, new { storeId, code = "SAVE25", discountKind = "Percentage", percentage = 25m, fixedAmountMinorUnits = (long?)null, maxDiscountMinorUnits = 20_000L, minimumBasketMinorUnits = 50_000L, currencyCode = "EGP", globalCap = 10, perUserLimit = 5, startsAt = now.AddMinutes(-1), endsAt = now.AddDays(30) }, HttpStatusCode.Created, ct: ct);
        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/pricing/coupons/{coupon.GetProperty("couponId").GetGuid():D}/activate", vendorUser, ct: ct);

        await AddCartItemsAsync(buyerId, storeId, ct, (sku1, 1), (sku2, 1));
        (Guid subOrderId, Guid orderGroupId, Guid paymentIntentId) = await PlaceConfirmedOrderAsync(buyerId, vendorUser, 57_500, "cpn-ret-1", "SAVE25", 1, ct);
        await ShipAndDeliverAsync(vendorUser, subOrderId, paymentIntentId, "ARAMEX", "Captured", "aramex-cpn-del", ct);

        fixture.Clock.Advance(TimeSpan.FromDays(14));
        Assert.Equal(1, (await fixture.Services.GetRequiredService<CloseReturnWindowsJob>().ExecuteAsync(ct)).TotalClosed);
        await fixture.WaitUntilAsync(async () => await QueryAsync(sp => sp.GetRequiredService<IPaymentsApi>().GetVendorBalanceAsync(storeId, "EGP", ct)) is { AvailableMinorUnits: 52_250 }, ct);

        // Closed-window buyer return rejected with ProblemDetails deadline metadata (US-ORD-05).
        (HttpStatusCode closedStatus, JsonElement closedProblem, _) = await fixture.SendJsonWithStatusAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderId:D}/returns", buyerId, new { reason = "Defective" }, ct: ct);
        Assert.Equal(HttpStatusCode.Conflict, closedStatus);
        Assert.Equal(14, closedProblem.GetProperty("returnWindowDays").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(closedProblem.GetProperty("returnWindowClosesAt").GetString()));

        // Vendor payout drains +52_250 to 0; post-settlement return on discounted Line 2 (22_500 net) creates -20_250 receivable.
        await fixture.RecordManualVendorPayoutAsync(storeId, 52_250, "EGP", $"payout:{storeId:N}:1", ct);
        Assert.Equal(0, (await QueryAsync(sp => sp.GetRequiredService<IPaymentsApi>().GetVendorBalanceAsync(storeId, "EGP", ct)))?.AvailableMinorUnits);

        Guid returnRequestId = Guid.CreateVersion7();
        ReturnCompletedIntegrationEvent returnEvent = new(Guid.CreateVersion7(), fixture.Clock.GetUtcNow(), returnRequestId, subOrderId, orderGroupId, buyerId, storeId, "Defective", 22_500, "EGP", "Post-settlement discounted line return");
        await fixture.PublishIntegrationEventAsync("ordering", OrderingEventTypes.ReturnCompleted, returnEvent.EventId, returnRequestId, returnEvent, ct);
        await fixture.WaitForPaymentStatusAsync(paymentIntentId, "PartiallyRefunded", ct);

        ReturnCompletedIntegrationEvent replay = returnEvent with { EventId = Guid.CreateVersion7() };
        await fixture.PublishIntegrationEventAsync("ordering", OrderingEventTypes.ReturnCompleted, replay.EventId, returnRequestId, replay, ct);
        await fixture.WaitForInboxMessageAsync("payments", replay.EventId, ct);

        Assert.Equal(22_500, (await QueryAsync(sp => sp.GetRequiredService<IPaymentsApi>().GetPaymentIntentAsync(paymentIntentId, ct)))?.RefundedAmountMinorUnits);
        Assert.Equal(-20_250, (await QueryAsync(sp => sp.GetRequiredService<IPaymentsApi>().GetVendorBalanceAsync(storeId, "EGP", ct)))?.AvailableMinorUnits);
        Assert.Equal(1, await fixture.QueryScalarAsync<int>("SELECT COUNT(*) FROM payments.journal_entries WHERE reference_type = 'ReturnReversal' AND reference_id = @RefId;", new { RefId = returnRequestId.ToString("D") }, ct));

        TrialBalanceDto tb = await QueryAsync(sp => sp.GetRequiredService<IPaymentsApi>().GetTrialBalanceAsync(fixture.Clock.GetUtcNow(), "EGP", ct));
        Assert.Equal(tb.TotalDebitsMinorUnits, tb.TotalCreditsMinorUnits);
        TrialBalanceLineDto commLine = Assert.Single(tb.Lines, l => l.AccountCode == "REVENUE:COMMISSION:EGP");
        Assert.Equal(2_250, commLine.TotalDebitsMinorUnits);
        Assert.Equal(5_250, commLine.TotalCreditsMinorUnits);
        Assert.Equal(0, await fixture.CountUnprocessedOrQuarantinedOutboxRowsAsync(ct));
    }

    private async Task AddCartItemsAsync(Guid buyerId, Guid storeId, CancellationToken ct, params (Guid SkuId, int Qty)[] items)
    {
        foreach ((Guid skuId, int qty) in items) { await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/ordering/cart/items", buyerId, new { skuId, storeId, quantity = qty }, ct: ct); }
    }

    private async Task<(Guid SubOrderId, Guid OrderGroupId, Guid PaymentIntentId)> PlaceConfirmedOrderAsync(Guid buyerId, Guid vendorUser, long expectedTotal, string key, string? couponCode, int pendingShipments, CancellationToken ct)
    {
        JsonElement checkout = await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/ordering/checkout", buyerId, new { paymentMethod = "Card", shippingAddress = CairoAddress, couponCode }, HttpStatusCode.Accepted, idempotencyKey: key, ct: ct);
        Guid orderGroupId = checkout.GetProperty("orderGroupId").GetGuid(), payId = checkout.GetProperty("paymentIntentId").GetGuid();
        Assert.Equal(expectedTotal, checkout.GetProperty("grandTotalMinorUnits").GetInt64());
        await fixture.PostPaymobWebhookAsync($"pm-{key}", "authorized", payId, $"tx-{key}", expectedTotal, ct);
        Guid subOrderId = (await fixture.WaitForBuyerOrdersAsync(buyerId, 1, ct)).Single(o => o.GetProperty("orderGroupId").GetGuid() == orderGroupId).GetProperty("subOrderId").GetGuid();
        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderId:D}/confirm", vendorUser, ct: ct);
        await fixture.WaitForPendingShipmentsAsync(pendingShipments, ct);
        return (subOrderId, orderGroupId, payId);
    }

    private async Task ShipAndDeliverAsync(Guid vendorUser, Guid subOrderId, Guid paymentIntentId, string carrier, string expectedPayStatus, string deliveryEventId, CancellationToken ct)
    {
        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderId:D}/pack", vendorUser, ct: ct);
        JsonElement ship = await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/fulfillment/shipments", vendorUser, new { subOrderId, carrierCode = carrier }, HttpStatusCode.Created, ct: ct);
        await fixture.WaitForSubOrdersStatusAsync([subOrderId], "Shipped", ct);
        await fixture.WaitForPaymentStatusAsync(paymentIntentId, expectedPayStatus, ct);
        fixture.Clock.Advance(TimeSpan.FromDays(1));
        await fixture.PostCourierDeliveredWebhookAsync(carrier, deliveryEventId, ship.GetProperty("trackingNumber").GetString()!, ct);
        await fixture.WaitForSubOrdersStatusAsync([subOrderId], "Delivered", ct);
    }

    private async Task<(Guid ReturnRequestId, Guid ReturnShipmentId)> RequestApproveReceiveReturnAsync(Guid buyerId, Guid vendorUser, Guid subOrderId, Guid payId, string reason, string scanId, CancellationToken ct)
    {
        Guid returnId = (await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderId:D}/returns", buyerId, new { reason, details = reason }, HttpStatusCode.Created, ct: ct)).GetProperty("returnRequestId").GetGuid();
        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/returns/{returnId:D}/approve", vendorUser, ct: ct);
        Guid returnShipId = await fixture.WaitForReturnShipmentIdAsync(subOrderId, ct);
        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/fulfillment/shipments/{returnShipId:D}/receive-return", vendorUser, new { scanEventId = scanId, warehouseLocation = "Cairo-WH" }, ct: ct);
        await fixture.WaitForPaymentStatusAsync(payId, "Refunded", ct);
        return (returnId, returnShipId);
    }

    private async Task<T> QueryAsync<T>(Func<IServiceProvider, Task<T>> query)
    {
        await using AsyncServiceScope scope = fixture.CreateScope();
        return await query(scope.ServiceProvider);
    }
}
