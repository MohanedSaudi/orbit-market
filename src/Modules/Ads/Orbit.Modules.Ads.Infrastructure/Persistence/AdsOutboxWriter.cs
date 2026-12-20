using System.Diagnostics;
using System.Text.Json;

using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Wallet;

namespace Orbit.Modules.Ads.Infrastructure.Persistence;

internal sealed class AdsOutboxWriter(
    AdsDbContext dbContext,
    IOutboxContext? outboxContext = null) : IAdsOutboxWriter
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = null,
    };

    public void EnqueueCampaignBudgetExhausted(
        CampaignId campaignId,
        Guid storeId,
        DateOnly budgetDate,
        Money dailyLimit,
        DateTimeOffset occurredAt)
    {
        Guid eventId = Guid.CreateVersion7(occurredAt);
        CampaignBudgetExhaustedIntegrationEvent payload = new(
            eventId,
            occurredAt,
            campaignId.Value,
            storeId,
            budgetDate,
            dailyLimit.MinorUnits,
            dailyLimit.Currency.Code);

        Enqueue(eventId, AdsEventTypes.CampaignBudgetExhausted, campaignId.Value.ToString(), occurredAt, payload);
    }

    public void EnqueueAdWalletLow(
        AdWalletId walletId,
        Guid storeId,
        Money balance,
        Money threshold,
        DateTimeOffset occurredAt)
    {
        Guid eventId = Guid.CreateVersion7(occurredAt);
        AdWalletLowIntegrationEvent payload = new(
            eventId,
            occurredAt,
            walletId.Value,
            storeId,
            balance.MinorUnits,
            threshold.MinorUnits,
            balance.Currency.Code);

        Enqueue(eventId, AdsEventTypes.AdWalletLow, walletId.Value.ToString(), occurredAt, payload);
    }

    public void EnqueueCampaignActivated(
        CampaignId campaignId,
        Guid storeId,
        DateTimeOffset occurredAt)
    {
        Guid eventId = Guid.CreateVersion7(occurredAt);
        CampaignActivatedIntegrationEvent payload = new(
            eventId,
            occurredAt,
            campaignId.Value,
            storeId);

        Enqueue(eventId, AdsEventTypes.CampaignActivated, campaignId.Value.ToString(), occurredAt, payload);
    }

    public void EnqueueAdSpendSettled(
        Guid settlementBatchId,
        CampaignId campaignId,
        Guid storeId,
        int clickCount,
        Money totalAmount,
        DateTimeOffset periodStartsAt,
        DateTimeOffset periodEndsAt,
        DateTimeOffset occurredAt)
    {
        Guid eventId = Guid.CreateVersion7(occurredAt);
        AdSpendSettledIntegrationEvent payload = new(
            eventId,
            occurredAt,
            settlementBatchId,
            campaignId.Value,
            storeId,
            clickCount,
            totalAmount.MinorUnits,
            totalAmount.Currency.Code,
            periodStartsAt,
            periodEndsAt);

        Enqueue(eventId, AdsEventTypes.AdSpendSettled, campaignId.Value.ToString(), occurredAt, payload);
    }

    private void Enqueue(
        Guid eventId,
        string eventType,
        string aggregateId,
        DateTimeOffset occurredAt,
        object payload)
    {
        string json = JsonSerializer.Serialize(payload, payload.GetType(), SerializerOptions);
        OutboxMessage message = OutboxMessage.Create(
            eventId: eventId,
            type: eventType,
            version: 1,
            occurredAt: occurredAt,
            correlationId: outboxContext?.CorrelationId,
            causationId: outboxContext?.CausationId,
            traceParent: outboxContext?.TraceParent ?? Activity.Current?.Id,
            aggregateId: aggregateId,
            aggregateVersion: 0L,
            payload: json);

        dbContext.OutboxMessages.Add(message);
    }
}
