using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Dapper;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Infrastructure.Jobs;
using Orbit.Modules.Vendors.IntegrationTests.Fixtures;

namespace Orbit.Modules.Vendors.IntegrationTests.Tiers;

[Collection(VendorsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class TierGraceMonthAndProPlanIntegrationTests(VendorsIntegrationFixture fixture)
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task ProPlanAuthorization_TierUpgrade_OneMonthGraceWarning_AndPostGraceDowngrade_PublishEventsEndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset month1 = new(2027, 1, 1, 2, 0, 0, TimeSpan.Zero), month2 = new(2027, 4, 15, 2, 0, 0, TimeSpan.Zero), month3 = new(2027, 5, 16, 2, 0, 0, TimeSpan.Zero);

        try
        {
            fixture.Clock.SetUtcNow(month1.AddDays(-20));
            (Guid storeId, Guid ownerId) = await CreateApprovedStoreAsync(ct);

            using HttpClient otherClient = fixture.CreateClient(Guid.CreateVersion7(), "VendorOwner");
            using HttpResponseMessage forbidden = await otherClient.PostAsync($"/api/v1/vendors/stores/{storeId:D}/plan/pro", null, ct);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

            using HttpClient ownerClient = fixture.CreateClient(ownerId, "VendorOwner");
            using HttpResponseMessage proRes = await ownerClient.PostAsync($"/api/v1/vendors/stores/{storeId:D}/plan/pro", null, ct);
            Assert.Equal(HttpStatusCode.OK, proRes.StatusCode);
            PlanSubscriptionDto? plan = await proRes.Content.ReadFromJsonAsync<PlanSubscriptionDto>(WebJson, ct);
            Assert.Equal("Pro", plan!.Plan);
            Assert.Equal(0.01m, plan.CommissionReductionRate);

            await fixture.FlushVendorsOutboxAsync(ct);
            ObservedVendorsEvent planEv = await fixture.WaitForObservedEventAsync(e => e.EventType == VendorEventTypes.VendorPlanChanged && e.AggregateId == storeId.ToString("D"), TimeSpan.FromSeconds(10), ct);
            Assert.Equal("Pro", JsonSerializer.Deserialize<VendorPlanChangedIntegrationEvent>(planEv.PayloadJson, WebJson)!.NewPlan);

            await using (NpgsqlConnection conn = await fixture.OpenDbConnectionAsync(ct))
            {
                await conn.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO vendors.vendor_metric_events (event_id, store_id, kind, occurred_at) SELECT gen_random_uuid(), @StoreId, 'OrderCompleted', @OccurredAt FROM generate_series(1, 105); INSERT INTO vendors.vendor_metric_events (event_id, store_id, kind, occurred_at, rating) VALUES (gen_random_uuid(), @StoreId, 'ReviewPublished', @OccurredAt, 5), (gen_random_uuid(), @StoreId, 'ReviewPublished', @OccurredAt, 4);",
                    new { StoreId = storeId, OccurredAt = month1.AddDays(-10) }, cancellationToken: ct));
            }

            fixture.Clock.SetUtcNow(month1);
            RecalculateTiersJob job = fixture.Services.GetRequiredService<RecalculateTiersJob>();
            Assert.True((await job.ExecuteAsync(ct)).TotalUpgraded >= 1);
            Assert.Equal(0, (await job.ExecuteAsync(ct)).TotalEvaluated);

            await fixture.FlushVendorsOutboxAsync(ct);
            await fixture.WaitForObservedEventAsync(e => IsTierChange(e, storeId, "Bronze", "Silver"), TimeSpan.FromSeconds(10), ct);
            Assert.Equal("Silver", (await ReadTierStateAsync(storeId, ct)).CurrentTier);

            fixture.Clock.SetUtcNow(month2);
            RecalculateTiersJobResult run2 = await job.ExecuteAsync(ct);
            Assert.True(run2.TotalWarned >= 1);
            Assert.Equal(0, run2.TotalDowngraded);
            TierRow graceRow = await ReadTierStateAsync(storeId, ct);
            Assert.Equal("Silver", graceRow.CurrentTier);
            Assert.Equal("Bronze", graceRow.PendingDowngradeTier);
            Assert.Equal(month2.AddMonths(1).UtcDateTime, graceRow.GraceEndsAt);

            await fixture.FlushVendorsOutboxAsync(ct);
            await fixture.WaitForObservedEventAsync(e => e.EventType == VendorEventTypes.VendorTierDowngradeWarning && e.AggregateId == storeId.ToString("D"), TimeSpan.FromSeconds(10), ct);

            fixture.Clock.SetUtcNow(month3);
            Assert.True((await job.ExecuteAsync(ct)).TotalDowngraded >= 1);
            TierRow downgradedRow = await ReadTierStateAsync(storeId, ct);
            Assert.Equal("Bronze", downgradedRow.CurrentTier);
            Assert.Null(downgradedRow.PendingDowngradeTier);
            Assert.Null(downgradedRow.GraceEndsAt);

            await fixture.FlushVendorsOutboxAsync(ct);
            await fixture.WaitForObservedEventAsync(e => IsTierChange(e, storeId, "Silver", "Bronze"), TimeSpan.FromSeconds(10), ct);
        }
        finally
        {
            fixture.Clock.SetUtcNow(DateTimeOffset.UtcNow);
        }
    }

    private static bool IsTierChange(ObservedVendorsEvent e, Guid storeId, string fromTier, string toTier)
    {
        if (e.EventType != VendorEventTypes.VendorTierChanged || e.AggregateId != storeId.ToString("D"))
        {
            return false;
        }

        VendorTierChangedIntegrationEvent? payload = JsonSerializer.Deserialize<VendorTierChangedIntegrationEvent>(e.PayloadJson, WebJson);
        return payload is not null && payload.PreviousTier == fromTier && payload.NewTier == toTier;
    }

    private async Task<(Guid StoreId, Guid OwnerId)> CreateApprovedStoreAsync(CancellationToken ct)
    {
        (Guid ownerId, _, _) = await fixture.SeedIdentityUserAsync("tier-owner", ct);
        (Guid adminId, _, _) = await fixture.SeedIdentityUserAsync("tier-admin", ct);
        using HttpClient applicant = fixture.CreateClient(ownerId, "Buyer");
        using HttpClient admin = fixture.CreateClient(adminId, "Admin");
        var docs = new[] { ("CommercialRegistration", "cr.pdf", "application/pdf"), ("TaxCard", "tax.pdf", "application/pdf"), ("NationalId", "nid.jpg", "image/jpeg"), ("BankAccountProof", "bank.pdf", "application/pdf") }
            .Select(d => new { documentType = d.Item1, fileName = d.Item2, storageKey = $"docs/{d.Item2}", contentType = d.Item3 });
        using HttpResponseMessage submitted = await applicant.PostAsJsonAsync("/api/v1/vendors/applications", new { businessName = "Luxor Looms", businessNameAr = "منسوجات الأقصر", documents = docs }, ct);
        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        Guid appId = (await submitted.Content.ReadFromJsonAsync<AppIdPayload>(WebJson, ct))!.ApplicationId;
        using HttpResponseMessage approved = await admin.PostAsync($"/api/v1/vendors/applications/{appId:D}/approve", null, ct);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        return ((await approved.Content.ReadFromJsonAsync<StoreIdPayload>(WebJson, ct))!.StoreId, ownerId);
    }

    private async Task<TierRow> ReadTierStateAsync(Guid storeId, CancellationToken ct)
    {
        await using NpgsqlConnection conn = await fixture.OpenDbConnectionAsync(ct);
        return await conn.QuerySingleAsync<TierRow>(new CommandDefinition(
            "SELECT current_tier AS CurrentTier, pending_downgrade_tier AS PendingDowngradeTier, grace_ends_at AS GraceEndsAt FROM vendors.vendor_metrics WHERE store_id = @StoreId;",
            new { StoreId = storeId }, cancellationToken: ct));
    }

    private sealed record AppIdPayload(Guid ApplicationId);
    private sealed record StoreIdPayload(Guid StoreId);
    private sealed class TierRow
    {
        public string CurrentTier { get; init; } = string.Empty;
        public string? PendingDowngradeTier { get; init; }
        public DateTime? GraceEndsAt { get; init; }
    }
}
