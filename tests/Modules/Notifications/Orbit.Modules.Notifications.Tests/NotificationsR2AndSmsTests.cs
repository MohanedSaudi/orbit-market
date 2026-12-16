using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Notifications.Channels;
using Orbit.Modules.Notifications.Consumers;
using Orbit.Modules.Notifications.Jobs;
using Orbit.Modules.Notifications.Rendering;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Reviews.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Notifications.Tests;

public sealed class NotificationsR2AndSmsTests
{
    [Theory]
    [InlineData("01012345678", "+201012345678")]
    [InlineData("+201112345678", "+201112345678")]
    [InlineData("201212345678", "+201212345678")]
    public async Task EgyptSmsSenderStub_NormalizesEgyptianNumbers_AndSends(string inputPhone, string expectedE164)
    {
        EgyptSmsSenderStub stub = new(
            Options.Create(new SmsOptions { Enabled = true }),
            NullLogger<EgyptSmsSenderStub>.Instance);

        SmsSendResult result = await stub.SendAsync(
            new SmsMessage(inputPhone, "Orbit alert", "ar", Guid.CreateVersion7()),
            TestContext.Current.CancellationToken);

        Assert.Equal(SmsDeliveryOutcome.Sent, result.Outcome);
        Assert.Equal(expectedE164, result.NormalizedPhoneNumber);
        Assert.False(string.IsNullOrWhiteSpace(result.ProviderMessageId));
    }

    [Fact]
    public async Task EgyptSmsSenderStub_RejectsNonEgyptianPhoneNumber()
    {
        EgyptSmsSenderStub stub = new(
            Options.Create(new SmsOptions { Enabled = true }),
            NullLogger<EgyptSmsSenderStub>.Instance);

        SmsSendResult result = await stub.SendAsync(
            new SmsMessage("+447911123456", "Test", "en", Guid.CreateVersion7()),
            TestContext.Current.CancellationToken);

        Assert.Equal(SmsDeliveryOutcome.PermanentFailure, result.Outcome);
    }

    [Fact]
    public async Task R2Consumers_DeliverTierPlanReturnReviewAndPayoutAlerts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        R2Harness harness = new();
        DateTimeOffset now = harness.Clock.GetUtcNow();
        Guid storeId = harness.StoreId;
        Guid buyerId = harness.BuyerId;

        await new OnVendorTierChangedHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(new VendorTierChangedIntegrationEvent(Guid.CreateVersion7(now), now, storeId, "Standard", "Gold", 0.02m), VendorEventTypes.VendorTierChanged), ct);

        await new OnVendorPlanChangedHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(new VendorPlanChangedIntegrationEvent(Guid.CreateVersion7(now), now, storeId, "Free", "Pro", 0.01m), VendorEventTypes.VendorPlanChanged), ct);

        await new OnReturnRequestedHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(new ReturnRequestedIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), Guid.CreateVersion7(now), buyerId, storeId, "Damaged", null, []), OrderingEventTypes.ReturnRequested), ct);

        await new OnReturnApprovedHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(new ReturnApprovedIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), Guid.CreateVersion7(now), buyerId, storeId, Guid.CreateVersion7(now)), OrderingEventTypes.ReturnApproved), ct);

        await new OnReturnRejectedHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(new ReturnRejectedIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), Guid.CreateVersion7(now), buyerId, storeId, Guid.CreateVersion7(now), "Used item"), OrderingEventTypes.ReturnRejected), ct);

        await new OnReviewSubmittedHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(new ReviewSubmittedIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), storeId, buyerId, 5), ReviewEventTypes.ReviewSubmitted), ct);

        await new OnReviewRejectedHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(new ReviewRejectedIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), buyerId, "Spam"), ReviewEventTypes.ReviewRejected), ct);

        await new OnPayoutSentHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(new PayoutSentIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), storeId, Guid.CreateVersion7(now), 25_000, "EGP", "TRX-123"), PaymentsEventTypes.PayoutSent), ct);

        await new OnPayoutFailedHandler(harness.ConsumerDispatcher).HandleAsync(
            Ctx(new PayoutFailedIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), storeId, Guid.CreateVersion7(now), 25_000, "EGP", "Invalid IBAN"), PaymentsEventTypes.PayoutFailed), ct);

        Assert.Equal(9, harness.EmailSender.Sent.Count);
        Assert.Equal(18, harness.Inbox.Requests.Count);
    }

    [Fact]
    public void NotificationsConsumers_RegistersAllR2EventsAndReviewsQueue()
    {
        ServiceCollection services = new();
        services.AddNotificationsConsumers();
        IntegrationEventTypeRegistry registry = new IntegrationEventTypeRegistry()
            .RegisterNotificationsConsumedEvents();

        string[] expectedTypes =
        [
            VendorEventTypes.VendorTierChanged,
            VendorEventTypes.VendorPlanChanged,
            OrderingEventTypes.ReturnRequested,
            OrderingEventTypes.ReturnApproved,
            OrderingEventTypes.ReturnRejected,
            ReviewEventTypes.ReviewSubmitted,
            ReviewEventTypes.ReviewRejected,
            PaymentsEventTypes.PayoutSent,
            PaymentsEventTypes.PayoutFailed,
        ];

        foreach (string eventType in expectedTypes)
        {
            Assert.True(registry.TryResolve(eventType, 1, out _), $"Expected registry to resolve {eventType}");
        }

        List<ConsumerQueueRegistration> queues = [.. services
            .Where(d => d.ServiceType == typeof(ConsumerQueueRegistration) && d.ImplementationInstance is ConsumerQueueRegistration)
            .Select(d => (ConsumerQueueRegistration)d.ImplementationInstance!)];

        Assert.Contains(queues, q => q.QueueName == NotificationsConsumers.ReviewsQueueName);
    }

    private static ConsumeContext<T> Ctx<T>(T msg, string eventType) where T : class =>
        new(msg, Guid.CreateVersion7(), eventType, 1, DateTimeOffset.UtcNow, typeof(T).Name, 1, "corr", null, null, 1, 3);

    private sealed class R2Harness
    {
        public FixedClock Clock { get; } = new(new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero));
        public Guid StoreId { get; } = Guid.CreateVersion7();
        public Guid BuyerId { get; } = Guid.CreateVersion7();
        public StubInboxStore Inbox { get; } = new();
        public StubPreferenceStore Preferences { get; } = new();
        public StubEmailSender EmailSender { get; } = new();
        public NotificationConsumerDispatcher ConsumerDispatcher { get; }

        public R2Harness()
        {
            NotificationDispatchService dispatchService = new(
                Inbox,
                new LocalizedTemplateStore(),
                EmailSender,
                new StubRetryScheduler(),
                Options.Create(new NotificationRetryOptions()),
                Clock,
                NullLogger<NotificationDispatchService>.Instance,
                Preferences);

            ConsumerDispatcher = new NotificationConsumerDispatcher(
                dispatchService,
                Options.Create(new NotificationRoutingOptions { DefaultLocale = "en" }),
                NullLogger<NotificationConsumerDispatcher>.Instance,
                new StubIdentityApi(BuyerId),
                new StubVendorsApi(StoreId));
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

    private sealed class StubIdentityApi(Guid buyerId) : IIdentityApi
    {
        public Task<UserProfileDto?> GetUserProfileAsync(Guid userId, CancellationToken cancellationToken)
            => Task.FromResult<UserProfileDto?>(userId == buyerId
                ? new UserProfileDto(buyerId, $"sub-{buyerId:N}", "buyer@orbit.local", null, "Buyer", true, "Active", DateTimeOffset.UnixEpoch)
                : null);

        public Task<bool> IsEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> IsUserSuspendedAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<IReadOnlyList<string>> GetUserRolesAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class StubVendorsApi(Guid storeId) : IVendorsApi
    {
        public Task<StoreDto?> GetStoreAsync(Guid id, CancellationToken cancellationToken)
            => Task.FromResult<StoreDto?>(id == storeId
                ? new StoreDto(storeId, Guid.Empty, "Cairo Crafts", "cairo-crafts", "Active", "Standard", "Free", "support@cairo.local", null, DateTimeOffset.UnixEpoch)
                : null);

        public Task<bool> IsStoreActiveAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> IsStoreMemberAsync(Guid id, Guid userId, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
