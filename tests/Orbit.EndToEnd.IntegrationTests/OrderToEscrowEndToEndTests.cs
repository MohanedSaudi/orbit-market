using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.EndToEnd.IntegrationTests.Fixtures;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Ordering.Contracts;
using Orbit.Modules.Ordering.Infrastructure.Jobs;
using Orbit.Modules.Payments.Contracts;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.EndToEnd.IntegrationTests;

[Collection(OrderToEscrowEndToEndSuite.Name)]
[Trait("Category", "Integration")]
public sealed class OrderToEscrowEndToEndTests(OrderToEscrowEndToEndFixture fixture)
{
    private static readonly object CairoAddress = new
    {
        recipientName = "Mona Hassan",
        phone = "+201001234567",
        line1 = "14 Maadi Street",
        city = "Cairo",
        governorateCode = "EG-C",
        postalCode = "11728",
        countryCode = "EG",
    };

    [Fact]
    public async Task MultiVendorOrderLifecycle_CheckoutTo14DayReturnWindowClose_BalancesTrialBalanceAndCreditsVendorBalances()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(ct);

        Guid buyerId = Guid.CreateVersion7();
        Guid vendorAUser = Guid.CreateVersion7();
        Guid vendorBUser = Guid.CreateVersion7();
        Guid storeA = await fixture.CreateApprovedStoreAsync(vendorAUser, "Nile Electronics", ct);
        Guid storeB = await fixture.CreateApprovedStoreAsync(vendorBUser, "Cairo Home", ct);

        Guid skuA = await fixture.PublishStockAndPriceSkuAsync(vendorAUser, storeA, "SKU-E2E-A", initialStock: 10, unitPriceMinorUnits: 10_000, ct);
        Guid skuB = await fixture.PublishStockAndPriceSkuAsync(vendorBUser, storeB, "SKU-E2E-B", initialStock: 10, unitPriceMinorUnits: 15_000, ct);

        // 1. Cart + idempotent multi-vendor checkout (US-ORD-01): A=2x10k+5k ship=25k, B=1x15k+5k ship=20k -> 45k total.
        await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/ordering/cart/items", buyerId, new { skuId = skuA, storeId = storeA, quantity = 2 }, ct: ct);
        await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/ordering/cart/items", buyerId, new { skuId = skuB, storeId = storeB, quantity = 1 }, ct: ct);

        object checkoutPayload = new { paymentMethod = "Card", shippingAddress = CairoAddress };
        JsonElement checkout = await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/ordering/checkout", buyerId, checkoutPayload, HttpStatusCode.Accepted, idempotencyKey: "e2e-checkout-1", ct: ct);
        JsonElement replay = await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/ordering/checkout", buyerId, checkoutPayload, HttpStatusCode.Accepted, idempotencyKey: "e2e-checkout-1", ct: ct);

        Guid paymentIntentId = checkout.GetProperty("paymentIntentId").GetGuid();
        Assert.Equal(checkout.GetProperty("orderGroupId").GetGuid(), replay.GetProperty("orderGroupId").GetGuid());
        Assert.Equal(45_000, checkout.GetProperty("grandTotalMinorUnits").GetInt64());

        // 2. Signed Paymob authorized webhook -> RabbitMQ -> Ordering creates 2 SubOrders.
        await fixture.PostPaymobWebhookAsync("pm-e2e-auth-1", "authorized", paymentIntentId, "pm-tx-e2e-1", 45_000, ct);
        IReadOnlyList<JsonElement> orders = await fixture.WaitForBuyerOrdersAsync(buyerId, expectedCount: 2, ct);
        Guid subOrderA = orders.Single(o => o.GetProperty("storeId").GetGuid() == storeA).GetProperty("subOrderId").GetGuid();
        Guid subOrderB = orders.Single(o => o.GetProperty("storeId").GetGuid() == storeB).GetProperty("subOrderId").GetGuid();

        // 3. Confirm -> Pick list (US-ORD-03) -> Pack.
        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderA:D}/confirm", vendorAUser, ct: ct);
        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderB:D}/confirm", vendorBUser, ct: ct);
        await fixture.WaitForPendingShipmentsAsync(expectedCount: 2, ct);

        JsonElement pickListA = await fixture.SendJsonAsync(HttpMethod.Get, $"/api/v1/ordering/stores/{storeA:D}/pick-list", vendorAUser, ct: ct);
        Assert.Equal(subOrderA, Assert.Single(pickListA.GetProperty("lines").EnumerateArray()).GetProperty("subOrderId").GetGuid());

        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderA:D}/pack", vendorAUser, ct: ct);
        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderB:D}/pack", vendorBUser, ct: ct);

        // 4. Ship (Store A via Bosta, Store B via Aramex) -> RabbitMQ -> Ordering marks Shipped & Payments captures into Escrow.
        JsonElement shipA = await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/fulfillment/shipments", vendorAUser, new { subOrderId = subOrderA, carrierCode = "BOSTA" }, HttpStatusCode.Created, ct: ct);
        JsonElement shipB = await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/fulfillment/shipments", vendorBUser, new { subOrderId = subOrderB, carrierCode = "ARAMEX" }, HttpStatusCode.Created, ct: ct);
        await fixture.WaitForSubOrdersStatusAsync([subOrderA, subOrderB], "Shipped", ct);
        await fixture.WaitForPaymentStatusAsync(paymentIntentId, "Captured", ct);

        // Post-ship buyer cancel returns 409 Conflict with returnFlowUrl (US-ORD-02).
        JsonElement postShipCancel = await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderA:D}/cancel", buyerId, new { reason = "Too late" }, HttpStatusCode.Conflict, ct: ct);
        Assert.Contains("/returns", postShipCancel.GetProperty("returnFlowUrl").GetString(), StringComparison.Ordinal);

        // 5. Signed Bosta & Aramex Delivered webhooks -> RabbitMQ -> Ordering marks Delivered & opens 14-day return window.
        fixture.Clock.Advance(TimeSpan.FromDays(1));
        await fixture.PostCourierDeliveredWebhookAsync("BOSTA", "bosta-e2e-del-a", shipA.GetProperty("trackingNumber").GetString()!, ct);
        await fixture.PostCourierDeliveredWebhookAsync("ARAMEX", "aramex-e2e-del-b", shipB.GetProperty("trackingNumber").GetString()!, ct);
        await fixture.WaitForSubOrdersStatusAsync([subOrderA, subOrderB], "Delivered", ct);

        // 6. Advance fake TimeProvider 13d (0 closed) -> +1d = 14d (2 closed) -> RabbitMQ -> Payments settles Escrow (US-PAY-01).
        CloseReturnWindowsJob job = fixture.Services.GetRequiredService<CloseReturnWindowsJob>();
        fixture.Clock.Advance(TimeSpan.FromDays(13));
        Assert.Equal(0, (await job.ExecuteAsync(ct)).TotalClosed);

        fixture.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(2, (await job.ExecuteAsync(ct)).TotalClosed);
        await fixture.WaitUntilAsync(async () =>
        {
            await using AsyncServiceScope s = fixture.CreateScope();
            IPaymentsApi p = s.ServiceProvider.GetRequiredService<IPaymentsApi>();
            return await p.GetVendorBalanceAsync(storeA, "EGP", ct) is { AvailableMinorUnits: > 0 }
                && await p.GetVendorBalanceAsync(storeB, "EGP", ct) is { AvailableMinorUnits: > 0 };
        }, ct);

        // 7. Assert balanced Trial Balance & exact R1 commission (10% on net goods excluding 5_000 flat shipping).
        await using AsyncServiceScope scope = fixture.CreateScope();
        IPaymentsApi paymentsApi = scope.ServiceProvider.GetRequiredService<IPaymentsApi>();
        IOrderingApi orderingApi = scope.ServiceProvider.GetRequiredService<IOrderingApi>();

        Assert.Equal("Completed", (await orderingApi.GetSubOrderSummaryAsync(subOrderA, ct))?.Status);
        Assert.Equal("Completed", (await orderingApi.GetSubOrderSummaryAsync(subOrderB, ct))?.Status);
        Assert.Equal(20_000 - 2_000 + 5_000, (await paymentsApi.GetVendorBalanceAsync(storeA, "EGP", ct))?.AvailableMinorUnits);
        Assert.Equal(15_000 - 1_500 + 5_000, (await paymentsApi.GetVendorBalanceAsync(storeB, "EGP", ct))?.AvailableMinorUnits);

        TrialBalanceDto tb = await paymentsApi.GetTrialBalanceAsync(fixture.Clock.GetUtcNow(), "EGP", ct);
        Assert.Equal(90_000, tb.TotalDebitsMinorUnits);
        Assert.Equal(tb.TotalDebitsMinorUnits, tb.TotalCreditsMinorUnits);
        Assert.Contains(tb.Lines, l => l.AccountCode == "LIABILITY:ESCROW:EGP" && l.TotalDebitsMinorUnits == 45_000 && l.TotalCreditsMinorUnits == 45_000);
        Assert.Contains(tb.Lines, l => l.AccountCode == "REVENUE:COMMISSION:EGP" && l.TotalCreditsMinorUnits == 3_500);
        Assert.Equal(0, await fixture.CountUnprocessedOrQuarantinedOutboxRowsAsync(ct));
    }

    [Fact]
    public async Task PrePackBuyerCancellation_VoidsPaymentAuthorizationAndReleasesReservedStock()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(ct);

        Guid buyerId = Guid.CreateVersion7();
        Guid vendorUser = Guid.CreateVersion7();
        Guid storeId = await fixture.CreateApprovedStoreAsync(vendorUser, "Alexandria Goods", ct);
        Guid skuId = await fixture.PublishStockAndPriceSkuAsync(vendorUser, storeId, "SKU-E2E-CANCEL", initialStock: 10, unitPriceMinorUnits: 12_000, ct);

        await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/ordering/cart/items", buyerId, new { skuId, storeId, quantity = 2 }, ct: ct);
        JsonElement checkout = await fixture.SendJsonAsync(HttpMethod.Post, "/api/v1/ordering/checkout", buyerId, new { paymentMethod = "Card", shippingAddress = CairoAddress }, HttpStatusCode.Accepted, idempotencyKey: "e2e-cancel-1", ct: ct);
        Guid paymentIntentId = checkout.GetProperty("paymentIntentId").GetGuid();

        await fixture.PostPaymobWebhookAsync("pm-e2e-auth-cancel", "authorized", paymentIntentId, "pm-tx-cancel-1", 29_000, ct);
        Guid subOrderId = (await fixture.WaitForBuyerOrdersAsync(buyerId, expectedCount: 1, ct))[0].GetProperty("subOrderId").GetGuid();
        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderId:D}/confirm", vendorUser, ct: ct);

        // Pre-pack buyer cancel -> RabbitMQ OrderCancelled -> Payments voids auth & Inventory releases stock (US-ORD-02).
        await fixture.SendJsonAsync(HttpMethod.Post, $"/api/v1/ordering/orders/{subOrderId:D}/cancel", buyerId, new { reason = "Changed mind" }, ct: ct);
        await fixture.WaitForPaymentStatusAsync(paymentIntentId, "Voided", ct);

        await fixture.WaitUntilAsync(async () =>
        {
            await using AsyncServiceScope s = fixture.CreateScope();
            StockItemDto? stock = await s.ServiceProvider.GetRequiredService<IInventoryApi>().GetStockAsync(skuId, ct);
            return stock is { Available: 10, Reserved: 0 };
        }, ct);

        await using AsyncServiceScope verifyScope = fixture.CreateScope();
        TrialBalanceDto tb = await verifyScope.ServiceProvider.GetRequiredService<IPaymentsApi>().GetTrialBalanceAsync(fixture.Clock.GetUtcNow(), "EGP", ct);
        Assert.Equal(0, tb.TotalDebitsMinorUnits);
        Assert.Equal(0, tb.TotalCreditsMinorUnits);
    }
}
