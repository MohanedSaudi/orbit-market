using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Notifications.Channels;
using Orbit.Modules.Notifications.Consumers;
using Orbit.Modules.Notifications.Jobs;
using Orbit.Modules.Notifications.Rendering;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Notifications.Tests;

public sealed class AdsAndPromoAlertsTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task AdsAndPromoConsumers_DeliverLocalizedVendorWarnings(string locale)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        AlertHarness harness = new(locale);
        DateTimeOffset now = harness.Clock.GetUtcNow();
        Guid storeId = harness.StoreId;
        Guid walletId = Guid.CreateVersion7(now);
        Guid campaignId = Guid.CreateVersion7(now);
        Guid couponId = Guid.CreateVersion7(now);

        await new OnAdWalletLowHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(
                new AdWalletLowIntegrationEvent(
                    Guid.CreateVersion7(now),
                    now,
                    walletId,
                    storeId,
                    BalanceMinorUnits: 5_000,
                    ThresholdMinorUnits: 10_000,
                    CurrencyCode: "EGP"),
                AdsEventTypes.AdWalletLow),
            ct);

        await new OnCampaignBudgetExhaustedHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(
                new CampaignBudgetExhaustedIntegrationEvent(
                    Guid.CreateVersion7(now),
                    now,
                    campaignId,
                    storeId,
                    BudgetDate: new DateOnly(2026, 12, 25),
                    DailyLimitMinorUnits: 50_000,
                    CurrencyCode: "EGP"),
                AdsEventTypes.CampaignBudgetExhausted),
            ct);

        await new OnCouponExhaustedHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(
                new CouponExhaustedIntegrationEvent(
                    Guid.CreateVersion7(now),
                    now,
                    couponId,
                    storeId,
                    CouponCode: "FLASH20",
                    GlobalCap: 100,
                    UsedCount: 100),
                PricingEventTypes.CouponExhausted),
            ct);

        Assert.Equal(3, harness.EmailSender.Sent.Count);
        Assert.Equal(6, harness.Inbox.Requests.Count);
        Assert.All(harness.EmailSender.Sent, email => Assert.Equal("ads@cairo.local", email.ToAddress));
        Assert.Contains(harness.EmailSender.Sent, e => e.HtmlBody.Contains("50.00", StringComparison.Ordinal) && e.HtmlBody.Contains("100.00", StringComparison.Ordinal));
        Assert.Contains(harness.EmailSender.Sent, e => e.HtmlBody.Contains("500.00", StringComparison.Ordinal) && e.HtmlBody.Contains("2026-12-25", StringComparison.Ordinal));
        Assert.Contains(harness.EmailSender.Sent, e => e.HtmlBody.Contains("FLASH20", StringComparison.Ordinal) && e.HtmlBody.Contains("100", StringComparison.Ordinal));
    }

    [Fact]
    public void NotificationsConsumers_RegistersAdsAndPricingQueues_AndEventTypes()
    {
        ServiceCollection services = new();
        services.AddNotificationsConsumers();
        IntegrationEventTypeRegistry registry = new IntegrationEventTypeRegistry()
            .RegisterNotificationsConsumedEvents();

        Assert.True(registry.TryResolve(AdsEventTypes.AdWalletLow, 1, out _));
        Assert.True(registry.TryResolve(AdsEventTypes.CampaignBudgetExhausted, 1, out _));
        Assert.True(registry.TryResolve(PricingEventTypes.CouponExhausted, 1, out _));

        List<ConsumerQueueRegistration> queues = [.. services
            .Where(d => d.ServiceType == typeof(ConsumerQueueRegistration) && d.ImplementationInstance is ConsumerQueueRegistration)
            .Select(d => (ConsumerQueueRegistration)d.ImplementationInstance!)];

        ConsumerQueueRegistration adsQueue = Assert.Single(queues, q => q.QueueName == NotificationsConsumers.AdsQueueName);
        Assert.Equal("ads", adsQueue.PublisherModule);
        Assert.Contains(AdsEventTypes.AdWalletLow, adsQueue.RoutingKeys);
        Assert.Contains(AdsEventTypes.CampaignBudgetExhausted, adsQueue.RoutingKeys);

        ConsumerQueueRegistration pricingQueue = Assert.Single(queues, q => q.QueueName == NotificationsConsumers.PricingQueueName);
        Assert.Equal("pricing", pricingQueue.PublisherModule);
        Assert.Contains(PricingEventTypes.CouponExhausted, pricingQueue.RoutingKeys);
    }

    private static ConsumeContext<T> Ctx<T>(T msg, string eventType)
        where T : class
        => new(msg, Guid.CreateVersion7(), eventType, 1, DateTimeOffset.UtcNow, typeof(T).Name, 1, "corr", null, null, 1, 3);

    private sealed class AlertHarness
    {
        public FixedClock Clock { get; } = new(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero));
        public Guid StoreId { get; } = Guid.CreateVersion7();
        public StubInboxStore Inbox { get; } = new();
        public StubEmailSender EmailSender { get; } = new();
        public NotificationConsumerDispatcher ConsumerDispatcher { get; }

        public AlertHarness(string locale)
        {
            NotificationDispatchService dispatchService = new(
                Inbox,
                new LocalizedTemplateStore(),
                EmailSender,
                new StubRetryScheduler(),
                Options.Create(new NotificationRetryOptions()),
                Clock,
                NullLogger<NotificationDispatchService>.Instance,
                new StubPreferenceStore());

            ConsumerDispatcher = new NotificationConsumerDispatcher(
                dispatchService,
                Options.Create(new NotificationRoutingOptions { DefaultLocale = locale }),
                NullLogger<NotificationConsumerDispatcher>.Instance,
                identityApi: null,
                vendorsApi: new StubVendorsApi(StoreId));
        }
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class StubInboxStore : INotificationInboxStore
    {
        private readonly HashSet<Guid> _events = [];
        public List<NotificationRequest> Requests { get; } = [];

        public Task<bool> TryRecordInboxEventAsync(Guid eventId, string eventType, string aggregateId, string payload, CancellationToken cancellationToken)
            => Task.FromResult(_events.Add(eventId));

        public Task AddRequestsAsync(IReadOnlyList<NotificationRequest> requests, CancellationToken cancellationToken)
        {
            Requests.AddRange(requests);
            return Task.CompletedTask;
        }

        public Task<NotificationRequest?> FindByIdAsync(NotificationRequestId id, CancellationToken cancellationToken)
            => Task.FromResult(Requests.FirstOrDefault(r => r.Id == id));

        public Task<IReadOnlyList<NotificationRequest>> ClaimDueFailedBatchAsync(DateTimeOffset asOfUtc, int batchSize, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<NotificationRequest>>([]);

        public Task SaveChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class StubPreferenceStore : INotificationPreferenceStore
    {
        public Task<Preference?> FindByUserIdAsync(Guid userId, CancellationToken cancellationToken)
            => Task.FromResult<Preference?>(null);

        public Task<Result<Preference>> UpsertAsync(Guid userId, bool emailEnabled, bool inAppEnabled, string preferredLocale, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task DeleteByUserIdAsync(Guid userId, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private sealed class StubEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Sent.Add(message);
            return Task.FromResult(EmailSendResult.Sent());
        }
    }

    private sealed class StubRetryScheduler : INotificationRetryScheduler
    {
        public Task ScheduleRetryAsync(NotificationRequestId notificationRequestId, DateTimeOffset runAtUtc, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private sealed class StubVendorsApi(Guid storeId) : IVendorsApi
    {
        public Task<StoreDto?> GetStoreAsync(Guid id, CancellationToken cancellationToken)
            => Task.FromResult<StoreDto?>(id == storeId
                ? new StoreDto(storeId, Guid.Empty, "Cairo Crafts", "cairo-crafts", "Active", "Standard", "Free", "ads@cairo.local", null, DateTimeOffset.UnixEpoch)
                : null);

        public Task<bool> IsStoreActiveAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> IsStoreMemberAsync(Guid id, Guid userId, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
