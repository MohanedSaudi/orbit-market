using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Idempotency;
using Orbit.Modules.Ads.Application.Abstractions;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Contracts;
using Orbit.Modules.Ads.Contracts.Dtos;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Domain.Placements;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Infrastructure.Fraud;
using Orbit.Modules.Ads.Presentation;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Ads.Application.Tests.Endpoints;

public sealed class AdsEndpointsTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly byte[] ClickSigningKey = "orbit-ads-endpoint-test-key-32b!"u8.ToArray();

    [Fact]
    public void Policies_MatchExpectedContractConstants()
    {
        Assert.Equal("Ads.Authenticated", AdsPolicies.Authenticated);
        Assert.Equal("Vendors.StoreMember", AdsPolicies.StoreMember);
        Assert.Equal("Admin", AdsPolicies.AdminOnly);
    }

    [Fact]
    public async Task PublicStorefrontRoutes_AllowAnonymous_ServeSponsoredSlotsPlacementsAndRecordClicks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid storeId = Guid.CreateVersion7(Now);
        Guid campaignId = Guid.CreateVersion7(Now);
        Guid productId = Guid.CreateVersion7(Now);
        Guid categoryId = Guid.CreateVersion7(Now);
        Guid slotId = Guid.CreateVersion7(Now);
        Guid bookingId = Guid.CreateVersion7(Now);

        await using AdsEndpointTestHost host = await AdsEndpointTestHost.StartAsync(ct);

        host.ReadStore.AuctionCandidates =
        [
            new AuctionCandidateRecord(
                campaignId,
                storeId,
                MaxCpcMinorUnits: 500,
                CurrencyCode: "EGP",
                ProductIds: [productId]),
        ];

        host.ReadStore.ActivePlacements =
        [
            new PlacementBookingDto(
                bookingId,
                slotId,
                storeId,
                Now.AddDays(-1),
                Now.AddDays(2),
                30_000,
                "EGP",
                "https://cdn.orbit.local/banners/hero.webp",
                "Active"),
        ];

        // 1. GET /api/v1/ads/sponsored-slots (anonymous)
        using HttpResponseMessage slotsRes = await host.Client.GetAsync(
            $"/api/v1/ads/sponsored-slots?q=phone&categoryId={categoryId:D}&maxSlots=2",
            ct);

        Assert.Equal(HttpStatusCode.OK, slotsRes.StatusCode);
        string slotsJson = await slotsRes.Content.ReadAsStringAsync(ct);
        using JsonDocument slotsDoc = JsonDocument.Parse(slotsJson);
        Assert.Equal(JsonValueKind.Array, slotsDoc.RootElement.ValueKind);
        JsonElement firstSlot = Assert.Single(slotsDoc.RootElement.EnumerateArray());
        Assert.Equal(campaignId.ToString("D"), firstSlot.GetProperty("campaignId").GetString());
        Assert.Equal(storeId.ToString("D"), firstSlot.GetProperty("storeId").GetString());
        Assert.Equal(productId.ToString("D"), firstSlot.GetProperty("productId").GetString());
        Assert.Equal(1, firstSlot.GetProperty("slotPosition").GetInt32());
        string clickToken = firstSlot.GetProperty("clickToken").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(clickToken));
        Assert.True(firstSlot.TryGetProperty("tokenExpiresAt", out _));

        // 2. POST /api/v1/ads/clicks with valid token -> { accepted: true, charged: true }
        using HttpResponseMessage clickRes = await host.Client.PostAsJsonAsync(
            "/api/v1/ads/clicks",
            new { clickToken },
            ct);

        Assert.Equal(HttpStatusCode.OK, clickRes.StatusCode);
        using JsonDocument clickDoc = JsonDocument.Parse(await clickRes.Content.ReadAsStringAsync(ct));
        Assert.True(clickDoc.RootElement.GetProperty("accepted").GetBoolean());
        Assert.True(clickDoc.RootElement.GetProperty("charged").GetBoolean());
        Assert.Single(host.ClickLog.Clicks);

        // 3. POST /api/v1/ads/clicks when fraud filter rejects -> { accepted: false, charged: false }
        host.FraudFilter.NextDecision = ClickFraudDecision.Invalid(ClickValidity.DuplicateSession, "duplicate_click");
        using HttpResponseMessage dupClickRes = await host.Client.PostAsJsonAsync(
            "/api/v1/ads/clicks",
            new { clickToken },
            ct);

        Assert.Equal(HttpStatusCode.OK, dupClickRes.StatusCode);
        using JsonDocument dupClickDoc = JsonDocument.Parse(await dupClickRes.Content.ReadAsStringAsync(ct));
        Assert.False(dupClickDoc.RootElement.GetProperty("accepted").GetBoolean());
        Assert.False(dupClickDoc.RootElement.GetProperty("charged").GetBoolean());

        // 4. POST /api/v1/ads/clicks with empty token -> 400 ProblemDetails
        using HttpResponseMessage invalidClickRes = await host.Client.PostAsJsonAsync(
            "/api/v1/ads/clicks",
            new { clickToken = "" },
            ct);

        await AssertProblemDetailsAsync(invalidClickRes, HttpStatusCode.BadRequest, ct);

        // 5. GET /api/v1/ads/placements?slotCode=HOMEPAGE_HERO (anonymous)
        using HttpResponseMessage placementsRes = await host.Client.GetAsync(
            "/api/v1/ads/placements?slotCode=HOMEPAGE_HERO",
            ct);

        Assert.Equal(HttpStatusCode.OK, placementsRes.StatusCode);
        Assert.Equal("HOMEPAGE_HERO", host.ReadStore.LastSlotCode);
        using JsonDocument placementsDoc = JsonDocument.Parse(await placementsRes.Content.ReadAsStringAsync(ct));
        JsonElement placement = Assert.Single(placementsDoc.RootElement.EnumerateArray());
        Assert.Equal(bookingId.ToString("D"), placement.GetProperty("bookingId").GetString());
        Assert.Equal("Active", placement.GetProperty("status").GetString());

        // 6. GET /api/v1/ads/placements without slotCode -> 400 ProblemDetails
        using HttpResponseMessage missingSlotRes = await host.Client.GetAsync("/api/v1/ads/placements", ct);
        await AssertProblemDetailsAsync(missingSlotRes, HttpStatusCode.BadRequest, ct);
    }

    [Fact]
    public async Task VendorRoutes_EnforceAuthenticationStoreMembershipAndAdminBypass()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid storeId = Guid.CreateVersion7(Now);
        Guid memberUserId = Guid.CreateVersion7(Now);
        Guid outsiderUserId = Guid.CreateVersion7(Now);
        Guid adminUserId = Guid.CreateVersion7(Now);

        await using AdsEndpointTestHost host = await AdsEndpointTestHost.StartAsync(ct);
        host.VendorsApi.AddActiveMember(storeId, memberUserId);
        host.ReadStore.StoreCampaigns = [];

        // 1. Unauthenticated -> 401
        using (HttpResponseMessage unauthRes = await host.Client.GetAsync($"/api/v1/ads/stores/{storeId:D}/campaigns", ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthRes.StatusCode);
        }

        using (HttpResponseMessage unauthSlots = await host.Client.GetAsync("/api/v1/ads/placement-slots", ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthSlots.StatusCode);
        }

        // 2. Authenticated missing user-id claim -> 401 ProblemDetails
        using (HttpRequestMessage missingSubReq = new(HttpMethod.Get, $"/api/v1/ads/stores/{storeId:D}/campaigns"))
        {
            missingSubReq.Headers.Add(TestAuthHandler.NoSubHeader, "true");
            using HttpResponseMessage missingSubRes = await host.Client.SendAsync(missingSubReq, ct);
            await AssertProblemDetailsAsync(missingSubRes, HttpStatusCode.Unauthorized, ct, expectedCode: "Ads.Unauthenticated");
        }

        // 3. Authenticated non-member -> 403 Forbidden ProblemDetails
        using (HttpRequestMessage outsiderReq = BuildAuthedRequest(
            HttpMethod.Get,
            $"/api/v1/ads/stores/{storeId:D}/campaigns",
            outsiderUserId))
        using (HttpResponseMessage outsiderRes = await host.Client.SendAsync(outsiderReq, ct))
        {
            await AssertProblemDetailsAsync(outsiderRes, HttpStatusCode.Forbidden, ct, expectedCode: "Ads.StoreForbidden");
        }

        // 4. Store member -> 200 OK
        using (HttpRequestMessage memberReq = BuildAuthedRequest(
            HttpMethod.Get,
            $"/api/v1/ads/stores/{storeId:D}/campaigns",
            memberUserId))
        using (HttpResponseMessage memberRes = await host.Client.SendAsync(memberReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, memberRes.StatusCode);
        }

        // 5. Admin bypasses store membership -> 200 OK
        using (HttpRequestMessage adminReq = BuildAuthedRequest(
            HttpMethod.Get,
            $"/api/v1/ads/stores/{storeId:D}/campaigns",
            adminUserId,
            isAdmin: true))
        using (HttpResponseMessage adminRes = await host.Client.SendAsync(adminReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, adminRes.StatusCode);
        }
    }

    [Fact]
    public async Task WalletRoutes_SupportOverviewIdempotentTopUpAndSalesTransfer()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid storeId = Guid.CreateVersion7(Now);
        Guid vendorUserId = Guid.CreateVersion7(Now);
        Guid walletId = Guid.CreateVersion7(Now);
        Guid entryId = Guid.CreateVersion7(Now);

        await using AdsEndpointTestHost host = await AdsEndpointTestHost.StartAsync(ct);
        host.VendorsApi.AddActiveMember(storeId, vendorUserId);

        // 1. Wallet not found -> 404 ProblemDetails
        using (HttpRequestMessage missingWalletReq = BuildAuthedRequest(
            HttpMethod.Get,
            $"/api/v1/ads/stores/{storeId:D}/wallet",
            vendorUserId))
        using (HttpResponseMessage missingWalletRes = await host.Client.SendAsync(missingWalletReq, ct))
        {
            await AssertProblemDetailsAsync(missingWalletRes, HttpStatusCode.NotFound, ct);
        }

        // 2. Wallet overview -> 200 OK with camelCase { wallet, entries }
        host.ReadStore.Wallet = new AdWalletDto(walletId, storeId, 25_000, 5_000, "EGP", Now);
        host.ReadStore.WalletEntries =
        [
            new WalletEntryDto(entryId, walletId, "Credit", "TopUp", 25_000, 25_000, "EGP", "topup-1", Now),
        ];

        using (HttpRequestMessage walletReq = BuildAuthedRequest(
            HttpMethod.Get,
            $"/api/v1/ads/stores/{storeId:D}/wallet",
            vendorUserId))
        using (HttpResponseMessage walletRes = await host.Client.SendAsync(walletReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, walletRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await walletRes.Content.ReadAsStringAsync(ct));
            JsonElement walletEl = doc.RootElement.GetProperty("wallet");
            Assert.Equal(walletId.ToString("D"), walletEl.GetProperty("walletId").GetString());
            Assert.Equal(25_000, walletEl.GetProperty("balanceMinorUnits").GetInt64());
            JsonElement entryEl = Assert.Single(doc.RootElement.GetProperty("entries").EnumerateArray());
            Assert.Equal(entryId.ToString("D"), entryEl.GetProperty("entryId").GetString());
        }

        // 3. Top-up missing Idempotency-Key -> 400 ProblemDetails
        using (HttpRequestMessage missingKeyReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/wallet/top-ups",
            vendorUserId,
            jsonBody: new { amountMinorUnits = 10_000, currencyCode = "EGP", paymentMethod = "card" }))
        using (HttpResponseMessage missingKeyRes = await host.Client.SendAsync(missingKeyReq, ct))
        {
            await AssertProblemDetailsAsync(missingKeyRes, HttpStatusCode.BadRequest, ct);
        }

        // 4. Top-up with Idempotency-Key -> 200 OK + replay + 422 payload mismatch
        Guid firstTopUpId;
        using (HttpRequestMessage topUpReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/wallet/top-ups",
            vendorUserId,
            jsonBody: new { amountMinorUnits = 10_000, currencyCode = "EGP", paymentMethod = "card" },
            idempotencyKey: "topup-idem-1"))
        using (HttpResponseMessage topUpRes = await host.Client.SendAsync(topUpReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, topUpRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await topUpRes.Content.ReadAsStringAsync(ct));
            firstTopUpId = Guid.Parse(doc.RootElement.GetProperty("topUpId").GetString()!);
            Assert.True(Guid.TryParse(doc.RootElement.GetProperty("paymentIntentId").GetString(), out _));
            Assert.Equal(10_000, doc.RootElement.GetProperty("amountMinorUnits").GetInt64());
            Assert.Equal("EGP", doc.RootElement.GetProperty("currencyCode").GetString());
            Assert.Equal("client-secret-token", doc.RootElement.GetProperty("clientToken").GetString());
            Assert.Equal("https://pay.orbit.example/3ds", doc.RootElement.GetProperty("redirectUrl").GetString());
        }

        using (HttpRequestMessage replayReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/wallet/top-ups",
            vendorUserId,
            jsonBody: new { amountMinorUnits = 10_000, currencyCode = "EGP", paymentMethod = "card" },
            idempotencyKey: "topup-idem-1"))
        using (HttpResponseMessage replayRes = await host.Client.SendAsync(replayReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, replayRes.StatusCode);
            Assert.Equal("true", Assert.Single(replayRes.Headers.GetValues(IdempotencyHttpHeaders.ReplayedHeaderName)));
            using JsonDocument doc = JsonDocument.Parse(await replayRes.Content.ReadAsStringAsync(ct));
            Assert.Equal(firstTopUpId, Guid.Parse(doc.RootElement.GetProperty("topUpId").GetString()!));
        }

        using (HttpRequestMessage mismatchReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/wallet/top-ups",
            vendorUserId,
            jsonBody: new { amountMinorUnits = 20_000, currencyCode = "EGP", paymentMethod = "card" },
            idempotencyKey: "topup-idem-1"))
        using (HttpResponseMessage mismatchRes = await host.Client.SendAsync(mismatchReq, ct))
        {
            await AssertProblemDetailsAsync(mismatchRes, HttpStatusCode.UnprocessableEntity, ct);
        }

        // 5. Sales balance transfer with Idempotency-Key -> 200 OK
        using (HttpRequestMessage transferReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/wallet/transfers",
            vendorUserId,
            jsonBody: new { amountMinorUnits = 5_000, currencyCode = "EGP" },
            idempotencyKey: "transfer-idem-1"))
        using (HttpResponseMessage transferRes = await host.Client.SendAsync(transferReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, transferRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await transferRes.Content.ReadAsStringAsync(ct));
            Assert.True(Guid.TryParse(doc.RootElement.GetProperty("walletId").GetString(), out _));
            Assert.True(Guid.TryParse(doc.RootElement.GetProperty("entryId").GetString(), out _));
            Assert.Equal(5_000, doc.RootElement.GetProperty("newBalanceMinorUnits").GetInt64());
            Assert.Equal("EGP", doc.RootElement.GetProperty("currencyCode").GetString());
            Assert.Equal("sales-transfer:transfer-idem-1", doc.RootElement.GetProperty("reference").GetString());
        }
    }

    [Fact]
    public async Task PlacementVendorRoutes_SupportSlotsCalendarBookAndCancel()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid storeId = Guid.CreateVersion7(Now);
        Guid vendorUserId = Guid.CreateVersion7(Now);
        Guid adminUserId = Guid.CreateVersion7(Now);

        await using AdsEndpointTestHost host = await AdsEndpointTestHost.StartAsync(ct);
        host.VendorsApi.AddActiveMember(storeId, vendorUserId);

        Currency egp = Currency.FromCode("EGP").Value;
        PlacementSlot slot = PlacementSlot.Create(
            "HOMEPAGE_HERO",
            "Homepage Hero",
            "بانر الصفحة الرئيسية",
            Money.FromMinorUnits(1_000, egp).Value,
            minDurationDays: 1,
            maxDurationDays: 14,
            host.Clock).Value;
        await host.Placements.AddSlotAsync(slot, ct);

        AdWallet wallet = AdWallet.Create(storeId, egp, null, host.Clock).Value;
        wallet.TopUp(Money.FromMinorUnits(20_000, egp).Value, "seed-topup", WalletEntryKind.TopUp, host.Clock);
        await host.Wallets.AddAsync(wallet, ct);

        host.ReadStore.PlacementSlots =
        [
            new PlacementSlotDto(slot.Id.Value, slot.Code, slot.NameEn, slot.NameAr, 1_000, "EGP", 1, 14, true),
        ];

        // 1. GET /api/v1/ads/placement-slots
        using (HttpRequestMessage slotsReq = BuildAuthedRequest(
            HttpMethod.Get,
            "/api/v1/ads/placement-slots",
            vendorUserId))
        using (HttpResponseMessage slotsRes = await host.Client.SendAsync(slotsReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, slotsRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await slotsRes.Content.ReadAsStringAsync(ct));
            JsonElement slotEl = Assert.Single(doc.RootElement.EnumerateArray());
            Assert.Equal(slot.Id.Value.ToString("D"), slotEl.GetProperty("slotId").GetString());
        }

        // 2. GET /api/v1/ads/stores/{storeId}/placements/calendar
        DateTimeOffset from = Now;
        DateTimeOffset to = Now.AddDays(7);
        host.ReadStore.CalendarBookings =
        [
            new PlacementBookingDto(Guid.CreateVersion7(Now), slot.Id.Value, storeId, from, from.AddDays(1), 1_000, "EGP", null, "Booked"),
        ];

        using (HttpRequestMessage calReq = BuildAuthedRequest(
            HttpMethod.Get,
            $"/api/v1/ads/stores/{storeId:D}/placements/calendar?slotId={slot.Id.Value:D}&from={Uri.EscapeDataString(from.ToString("O"))}&to={Uri.EscapeDataString(to.ToString("O"))}",
            vendorUserId))
        using (HttpResponseMessage calRes = await host.Client.SendAsync(calReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, calRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await calRes.Content.ReadAsStringAsync(ct));
            Assert.Single(doc.RootElement.GetProperty("bookings").EnumerateArray());
        }

        // Invalid calendar range -> 400 ProblemDetails
        using (HttpRequestMessage badCalReq = BuildAuthedRequest(
            HttpMethod.Get,
            $"/api/v1/ads/stores/{storeId:D}/placements/calendar?slotId={slot.Id.Value:D}&from={Uri.EscapeDataString(to.ToString("O"))}&to={Uri.EscapeDataString(from.ToString("O"))}",
            vendorUserId))
        using (HttpResponseMessage badCalRes = await host.Client.SendAsync(badCalReq, ct))
        {
            await AssertProblemDetailsAsync(badCalRes, HttpStatusCode.BadRequest, ct);
        }

        // 3. POST /api/v1/ads/stores/{storeId}/placements/bookings
        DateTimeOffset bookStart = Now.AddDays(2);
        DateTimeOffset bookEnd = Now.AddDays(4);
        Guid bookingId;
        using (HttpRequestMessage bookReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/placements/bookings",
            vendorUserId,
            jsonBody: new
            {
                slotId = slot.Id.Value,
                startsAt = bookStart,
                endsAt = bookEnd,
                creativeUrl = "https://cdn.orbit.local/banners/summer.webp",
            },
            idempotencyKey: "book-idem-1"))
        using (HttpResponseMessage bookRes = await host.Client.SendAsync(bookReq, ct))
        {
            Assert.Equal(HttpStatusCode.Created, bookRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await bookRes.Content.ReadAsStringAsync(ct));
            bookingId = Guid.Parse(doc.RootElement.GetProperty("bookingId").GetString()!);
            Assert.Equal(slot.Id.Value.ToString("D"), doc.RootElement.GetProperty("slotId").GetString());
            Assert.Equal(storeId.ToString("D"), doc.RootElement.GetProperty("storeId").GetString());
            Assert.Equal(2_000, doc.RootElement.GetProperty("totalFeeMinorUnits").GetInt64());
            Assert.Equal("EGP", doc.RootElement.GetProperty("currencyCode").GetString());
            Assert.Equal(18_000, doc.RootElement.GetProperty("walletBalanceAfterMinorUnits").GetInt64());
        }

        // 4. POST /api/v1/ads/stores/{storeId}/placements/bookings/{bookingId}/cancel (vendor -> 0 refund)
        using (HttpRequestMessage cancelReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/placements/bookings/{bookingId:D}/cancel",
            vendorUserId,
            jsonBody: new { reason = "Changed schedule" }))
        using (HttpResponseMessage cancelRes = await host.Client.SendAsync(cancelReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, cancelRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await cancelRes.Content.ReadAsStringAsync(ct));
            Assert.Equal(bookingId.ToString("D"), doc.RootElement.GetProperty("bookingId").GetString());
            Assert.Equal(0, doc.RootElement.GetProperty("refundMinorUnits").GetInt64());
            Assert.Equal("EGP", doc.RootElement.GetProperty("currencyCode").GetString());
        }

        // Book another slot and cancel as Admin (platform cancel -> pro-rata refund)
        Guid platformBookingId;
        using (HttpRequestMessage book2Req = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/placements/bookings",
            vendorUserId,
            jsonBody: new
            {
                slotId = slot.Id.Value,
                startsAt = Now.AddDays(5),
                endsAt = Now.AddDays(7),
                creativeUrl = (string?)null,
            },
            idempotencyKey: "book-idem-2"))
        using (HttpResponseMessage book2Res = await host.Client.SendAsync(book2Req, ct))
        {
            Assert.Equal(HttpStatusCode.Created, book2Res.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await book2Res.Content.ReadAsStringAsync(ct));
            platformBookingId = Guid.Parse(doc.RootElement.GetProperty("bookingId").GetString()!);
        }

        using (HttpRequestMessage adminCancelReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/placements/bookings/{platformBookingId:D}/cancel",
            adminUserId,
            isAdmin: true,
            jsonBody: new { reason = "Platform override" }))
        using (HttpResponseMessage adminCancelRes = await host.Client.SendAsync(adminCancelReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, adminCancelRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await adminCancelRes.Content.ReadAsStringAsync(ct));
            Assert.Equal(2_000, doc.RootElement.GetProperty("refundMinorUnits").GetInt64());
        }
    }

    [Fact]
    public async Task CampaignRoutes_SupportListCreateUpdateControlsAndStatusTransitions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid storeId = Guid.CreateVersion7(Now);
        Guid vendorUserId = Guid.CreateVersion7(Now);
        Guid productId = Guid.CreateVersion7(Now);

        await using AdsEndpointTestHost host = await AdsEndpointTestHost.StartAsync(ct);
        host.VendorsApi.AddActiveMember(storeId, vendorUserId);

        // 1. POST /api/v1/ads/stores/{storeId}/campaigns -> 201 Created CampaignPerformanceDto
        Guid campaignId;
        using (HttpRequestMessage createReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/campaigns",
            vendorUserId,
            jsonBody: new
            {
                name = "Ramadan Electronics",
                maxCpcMinorUnits = 250,
                dailyBudgetLimitMinorUnits = 10_000,
                currencyCode = "EGP",
                targetProductId = productId,
                scheduleStartsAt = Now,
                scheduleEndsAt = Now.AddDays(14),
            }))
        using (HttpResponseMessage createRes = await host.Client.SendAsync(createReq, ct))
        {
            Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await createRes.Content.ReadAsStringAsync(ct));
            campaignId = Guid.Parse(doc.RootElement.GetProperty("campaignId").GetString()!);
            Assert.Equal(storeId.ToString("D"), doc.RootElement.GetProperty("storeId").GetString());
            Assert.Equal("Ramadan Electronics", doc.RootElement.GetProperty("name").GetString());
            Assert.Equal("Draft", doc.RootElement.GetProperty("status").GetString());
            Assert.Equal(250, doc.RootElement.GetProperty("maxCpcMinorUnits").GetInt64());
            Assert.Equal(10_000, doc.RootElement.GetProperty("dailyBudgetLimitMinorUnits").GetInt64());
            Assert.Equal(0, doc.RootElement.GetProperty("impressions").GetInt64());
            Assert.Equal(0, doc.RootElement.GetProperty("clicks").GetInt64());
            Assert.Equal(0, doc.RootElement.GetProperty("spendMinorUnits").GetInt64());
            Assert.Equal(0, doc.RootElement.GetProperty("conversions").GetInt64());
            Assert.Equal(0, doc.RootElement.GetProperty("revenueMinorUnits").GetInt64());
        }

        // 2. PUT /api/v1/ads/stores/{storeId}/campaigns/{campaignId}/controls -> 200 OK
        using (HttpRequestMessage controlsReq = BuildAuthedRequest(
            HttpMethod.Put,
            $"/api/v1/ads/stores/{storeId:D}/campaigns/{campaignId:D}/controls",
            vendorUserId,
            jsonBody: new
            {
                maxCpcMinorUnits = 400,
                dailyBudgetLimitMinorUnits = 20_000,
            }))
        using (HttpResponseMessage controlsRes = await host.Client.SendAsync(controlsReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, controlsRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await controlsRes.Content.ReadAsStringAsync(ct));
            Assert.Equal(400, doc.RootElement.GetProperty("maxCpcMinorUnits").GetInt64());
            Assert.Equal(20_000, doc.RootElement.GetProperty("dailyBudgetLimitMinorUnits").GetInt64());
        }

        // 3. POST /api/v1/ads/stores/{storeId}/campaigns/{campaignId}/status -> Active then Paused
        using (HttpRequestMessage activateReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/campaigns/{campaignId:D}/status",
            vendorUserId,
            jsonBody: new { status = "Active" }))
        using (HttpResponseMessage activateRes = await host.Client.SendAsync(activateReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, activateRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await activateRes.Content.ReadAsStringAsync(ct));
            Assert.Equal("Active", doc.RootElement.GetProperty("status").GetString());
        }

        using (HttpRequestMessage pauseReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/campaigns/{campaignId:D}/status",
            vendorUserId,
            jsonBody: new { status = "Paused" }))
        using (HttpResponseMessage pauseRes = await host.Client.SendAsync(pauseReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, pauseRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await pauseRes.Content.ReadAsStringAsync(ct));
            Assert.Equal("Paused", doc.RootElement.GetProperty("status").GetString());
        }

        // Invalid status -> 400 ProblemDetails
        using (HttpRequestMessage invalidStatusReq = BuildAuthedRequest(
            HttpMethod.Post,
            $"/api/v1/ads/stores/{storeId:D}/campaigns/{campaignId:D}/status",
            vendorUserId,
            jsonBody: new { status = "Ended" }))
        using (HttpResponseMessage invalidStatusRes = await host.Client.SendAsync(invalidStatusReq, ct))
        {
            await AssertProblemDetailsAsync(invalidStatusRes, HttpStatusCode.BadRequest, ct);
        }

        // 4. GET /api/v1/ads/stores/{storeId}/campaigns -> 200 OK
        host.ReadStore.StoreCampaigns =
        [
            new CampaignPerformanceDto(
                campaignId,
                storeId,
                "Ramadan Electronics",
                "Paused",
                400,
                20_000,
                1_200,
                "EGP",
                DateOnly.FromDateTime(Now.UtcDateTime),
                Now,
                Now.AddDays(14),
                Impressions: 0,
                Clicks: 3,
                SpendMinorUnits: 1_200,
                Conversions: 0,
                RevenueMinorUnits: 0),
        ];

        using (HttpRequestMessage listReq = BuildAuthedRequest(
            HttpMethod.Get,
            $"/api/v1/ads/stores/{storeId:D}/campaigns",
            vendorUserId))
        using (HttpResponseMessage listRes = await host.Client.SendAsync(listReq, ct))
        {
            Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
            using JsonDocument doc = JsonDocument.Parse(await listRes.Content.ReadAsStringAsync(ct));
            JsonElement item = Assert.Single(doc.RootElement.EnumerateArray());
            Assert.Equal(campaignId.ToString("D"), item.GetProperty("campaignId").GetString());
            Assert.Equal(3, item.GetProperty("clicks").GetInt64());
            Assert.Equal(1_200, item.GetProperty("spendMinorUnits").GetInt64());
        }
    }

    private static HttpRequestMessage BuildAuthedRequest(
        HttpMethod method,
        string url,
        Guid userId,
        bool isAdmin = false,
        object? jsonBody = null,
        string? idempotencyKey = null)
    {
        HttpRequestMessage req = new(method, url);
        req.Headers.Add(TestAuthHandler.UserIdHeader, userId.ToString("D"));
        if (isAdmin)
        {
            req.Headers.Add(TestAuthHandler.AdminHeader, "true");
        }

        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            req.Headers.Add(IdempotencyHttpHeaders.HeaderName, idempotencyKey);
        }

        if (jsonBody is not null)
        {
            req.Content = JsonContent.Create(jsonBody);
        }

        return req;
    }

    private static async Task AssertProblemDetailsAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        CancellationToken ct,
        string? expectedCode = null)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        string body = await response.Content.ReadAsStringAsync(ct);
        using JsonDocument doc = JsonDocument.Parse(body);
        Assert.Equal((int)expectedStatus, doc.RootElement.GetProperty("status").GetInt32());
        Assert.True(doc.RootElement.TryGetProperty("code", out JsonElement codeEl));
        Assert.False(string.IsNullOrWhiteSpace(codeEl.GetString()));
        if (expectedCode is not null)
        {
            Assert.Equal(expectedCode, codeEl.GetString());
        }
    }

    private sealed class AdsEndpointTestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private AdsEndpointTestHost(
            WebApplication app,
            HttpClient client,
            FixedClock clock,
            FakeVendorsMemberApi vendorsApi,
            FakeAdsReadStore readStore,
            InMemoryAdWalletRepository wallets,
            InMemoryPlacementBookingRepository placements,
            InMemoryCampaignRepository campaigns,
            StubClickFraudFilter fraudFilter,
            StubClickLogWriter clickLog)
        {
            _app = app;
            Client = client;
            Clock = clock;
            VendorsApi = vendorsApi;
            ReadStore = readStore;
            Wallets = wallets;
            Placements = placements;
            Campaigns = campaigns;
            FraudFilter = fraudFilter;
            ClickLog = clickLog;
        }

        public HttpClient Client { get; }

        public FixedClock Clock { get; }

        public FakeVendorsMemberApi VendorsApi { get; }

        public FakeAdsReadStore ReadStore { get; }

        public InMemoryAdWalletRepository Wallets { get; }

        public InMemoryPlacementBookingRepository Placements { get; }

        public InMemoryCampaignRepository Campaigns { get; }

        public StubClickFraudFilter FraudFilter { get; }

        public StubClickLogWriter ClickLog { get; }

        public static async Task<AdsEndpointTestHost> StartAsync(CancellationToken ct)
        {
            FixedClock clock = new(Now);
            FakeVendorsMemberApi vendorsApi = new();
            FakeAdsReadStore readStore = new();
            InMemoryAdWalletRepository wallets = new();
            InMemoryPlacementBookingRepository placements = new();
            InMemoryCampaignRepository campaigns = new();
            StubClickFraudFilter fraudFilter = new();
            StubClickLogWriter clickLog = new();
            InMemoryTestIdempotencyStore idempotencyStore = new();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddLogging();
            builder.Services.AddProblemDetails();
            builder.Services.AddSingleton<TimeProvider>(clock);
            builder.Services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            builder.Services.AddAdsAuthorization();

            builder.Services.AddSingleton<IVendorsApi>(vendorsApi);
            builder.Services.AddSingleton<IAdsReadStore>(readStore);
            builder.Services.AddSingleton<IAdWalletRepository>(wallets);
            builder.Services.AddSingleton<IPlacementBookingRepository>(placements);
            builder.Services.AddSingleton<ICampaignRepository>(campaigns);
            builder.Services.AddSingleton<IAdTopUpPaymentGateway, FakeAdTopUpPaymentGateway>();
            builder.Services.AddSingleton<ISalesBalanceTransferGateway, FakeSalesBalanceTransferGateway>();
            builder.Services.AddSingleton<IExpiredPlacementBatchClaimer>(new FakeExpiredPlacementBatchClaimer([]));
            builder.Services.AddSingleton<IClickTokenSigner>(new HmacClickTokenSigner(ClickSigningKey));
            builder.Services.AddSingleton<IClickTelemetryHasher>(new HmacClickTelemetryHasher(ClickSigningKey));
            builder.Services.AddSingleton<IClickFraudFilter>(fraudFilter);
            builder.Services.AddSingleton<IAtomicBudgetCounter, StubAtomicBudgetCounter>();
            builder.Services.AddSingleton<IAtomicWalletDebit, StubAtomicWalletDebit>();
            builder.Services.AddSingleton<IClickLogWriter>(clickLog);
            builder.Services.AddSingleton<IAdsOutboxWriter, StubAdsOutboxWriter>();
            builder.Services.AddScoped<IAdsUnitOfWork, FakeAdsUnitOfWork>();
            builder.Services.AddModuleUnitOfWork<IAdsUnitOfWork, IAdsUnitOfWork>();
            builder.Services.AddSingleton<IIdempotencyStore>(idempotencyStore);
            builder.Services.AddOrbitIdempotency();
            builder.Services.AddScoped<IAdsApi, Application.PublicApi.AdsApi>();
            builder.Services.AddOrbitDispatcher(options =>
                options.RegisterServicesFromAssemblyContaining<IAdsUnitOfWork>());

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapAdsEndpoints();

            await app.StartAsync(ct).ConfigureAwait(false);
            HttpClient client = new() { BaseAddress = new Uri(app.Urls.First()) };

            return new AdsEndpointTestHost(
                app,
                client,
                clock,
                vendorsApi,
                readStore,
                wallets,
                placements,
                campaigns,
                fraudFilter,
                clickLog);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeVendorsMemberApi : IVendorsApi
    {
        private readonly HashSet<Guid> _activeStores = [];
        private readonly HashSet<(Guid StoreId, Guid UserId)> _memberships = [];

        public void AddActiveMember(Guid storeId, Guid userId)
        {
            _activeStores.Add(storeId);
            _memberships.Add((storeId, userId));
        }

        public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult<StoreDto?>(null);

        public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult(_activeStores.Contains(storeId));

        public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(_memberships.Contains((storeId, userId)));
    }

    private sealed class StubClickFraudFilter : IClickFraudFilter
    {
        public ClickFraudDecision NextDecision { get; set; } = ClickFraudDecision.Valid();

        public Task<ClickFraudDecision> EvaluateAsync(
            ClickTokenPayload payload,
            string sessionId,
            string? userAgent,
            DateTimeOffset now,
            CancellationToken cancellationToken) =>
            Task.FromResult(NextDecision);
    }

    private sealed class StubAtomicBudgetCounter : IAtomicBudgetCounter
    {
        public Task<AtomicBudgetSpendResult> TrySpendAsync(
            CampaignId campaignId,
            Guid storeId,
            Money amount,
            DateOnly budgetDate,
            CancellationToken cancellationToken) =>
            Task.FromResult(AtomicBudgetSpendResult.Success(
                campaignId,
                storeId,
                50_000,
                amount.MinorUnits,
                budgetDate,
                exhaustedNow: false));
    }

    private sealed class StubAtomicWalletDebit : IAtomicWalletDebit
    {
        public Task<AtomicWalletDebitResult> TryDebitAsync(
            Guid storeId,
            Money amount,
            string reference,
            CancellationToken cancellationToken) =>
            Task.FromResult(AtomicWalletDebitResult.Success(
                AdWalletId.From(Guid.CreateVersion7(Now)),
                storeId,
                99_500,
                5_000,
                amount.Currency,
                lowBalanceTriggered: false));
    }

    private sealed class StubClickLogWriter : IClickLogWriter
    {
        public List<AdClick> Clicks { get; } = [];

        public Task AddAsync(AdClick click, CancellationToken cancellationToken)
        {
            Clicks.Add(click);
            return Task.CompletedTask;
        }
    }

    private sealed class StubAdsOutboxWriter : IAdsOutboxWriter
    {
        public void EnqueueCampaignBudgetExhausted(CampaignId campaignId, Guid storeId, DateOnly budgetDate, Money dailyLimit, DateTimeOffset occurredAt)
        {
        }

        public void EnqueueAdWalletLow(AdWalletId walletId, Guid storeId, Money balance, Money threshold, DateTimeOffset occurredAt)
        {
        }

        public void EnqueueCampaignActivated(CampaignId campaignId, Guid storeId, DateTimeOffset occurredAt)
        {
        }

        public void EnqueueAdSpendSettled(Guid settlementBatchId, CampaignId campaignId, Guid storeId, int clickCount, Money totalAmount, DateTimeOffset periodStartsAt, DateTimeOffset periodEndsAt, DateTimeOffset occurredAt)
        {
        }
    }

    private sealed class InMemoryTestIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<(string Scope, string Key), (string Hash, bool Completed, SerializedIdempotencyResult? Result)> _entries = [];

        public Task<IdempotencyEntry<TResponse>> TryBeginAsync<TResponse>(IdempotencyRequest request, CancellationToken cancellationToken)
            where TResponse : Result
        {
            (string Scope, string Key) composite = (request.Scope, request.Key);
            if (_entries.TryGetValue(composite, out var existing))
            {
                if (!string.Equals(existing.Hash, request.RequestHash, StringComparison.Ordinal))
                {
                    return Task.FromResult(IdempotencyEntry.PayloadMismatch<TResponse>());
                }

                if (!existing.Completed)
                {
                    return Task.FromResult(IdempotencyEntry.InProgress<TResponse>());
                }

                return Task.FromResult(IdempotencyEntry.Completed(IdempotencyResultSerializer.Deserialize<TResponse>(existing.Result!)));
            }

            _entries[composite] = (request.RequestHash, false, null);
            return Task.FromResult(IdempotencyEntry.Started<TResponse>(Guid.CreateVersion7()));
        }

        public Task CompleteAsync<TResponse>(IdempotencyRequest request, Guid reservationId, TResponse response, CancellationToken cancellationToken)
            where TResponse : Result
        {
            _entries[(request.Scope, request.Key)] = (request.RequestHash, true, IdempotencyResultSerializer.Serialize(response));
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(IdempotencyRequest request, Guid reservationId, CancellationToken cancellationToken)
        {
            _entries.Remove((request.Scope, request.Key));
            return Task.CompletedTask;
        }
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "Test";
        public const string UserIdHeader = "X-Test-UserId";
        public const string AdminHeader = "X-Test-Admin";
        public const string NoSubHeader = "X-Test-NoSub";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers.ContainsKey(NoSubHeader))
            {
                ClaimsPrincipal noSubPrincipal = new(new ClaimsIdentity([], SchemeName));
                return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(noSubPrincipal, SchemeName)));
            }

            if (!Request.Headers.TryGetValue(UserIdHeader, out var values) || string.IsNullOrWhiteSpace(values.ToString()))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new Claim("sub", values.ToString())];
            if (Request.Headers.ContainsKey(AdminHeader))
            {
                claims.Add(new Claim(ClaimTypes.Role, "Admin"));
            }

            ClaimsPrincipal principal = new(new ClaimsIdentity(claims, SchemeName));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
    }
}
