using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Notifications.Channels;
using Orbit.Modules.Notifications.Consumers;
using Orbit.Modules.Notifications.Jobs;
using Orbit.Modules.Notifications.Rendering;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Notifications.Tests;

public sealed class NotificationConsumersAndPreferencesTests
{
    [Theory]
    [InlineData("ar", "تم تقديم طلب بائع جديد")]
    [InlineData("en", "New vendor application submitted")]
    public async Task VendorApplicationSubmitted_DispatchesLocalizedEmailAndInAppToReviewers(
        string locale,
        string expectedSubjectPrefix)
    {
        TestHarness harness = new();
        await harness.Preferences.UpsertAsync(
            harness.Routing.ReviewersUserId,
            emailEnabled: true,
            inAppEnabled: true,
            preferredLocale: locale,
            TestContext.Current.CancellationToken);

        Guid applicationId = Guid.CreateVersion7(harness.Clock.GetUtcNow());
        VendorApplicationSubmittedIntegrationEvent evt = new(
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            harness.Clock.GetUtcNow(),
            applicationId,
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            "Cairo Crafts");

        OnVendorApplicationSubmittedHandler handler = new(harness.ConsumerDispatcher);
        await handler.HandleAsync(CreateContext(evt, VendorEventTypes.VendorApplicationSubmitted), TestContext.Current.CancellationToken);

        EmailMessage email = Assert.Single(harness.EmailSender.Sent);
        Assert.Equal(harness.Routing.ReviewersEmail, email.ToAddress);
        Assert.Equal(locale, email.Locale);
        Assert.StartsWith(expectedSubjectPrefix, email.Subject, StringComparison.Ordinal);
        Assert.Contains("Cairo Crafts", email.HtmlBody, StringComparison.Ordinal);
        Assert.Contains(applicationId.ToString("D"), email.HtmlBody, StringComparison.Ordinal);

        Assert.Equal(2, harness.Inbox.Requests.Count);
        Assert.Contains(harness.Inbox.Requests, r => r.Channel == NotificationChannel.Email && r.RecipientUserId == harness.Routing.ReviewersUserId);
        Assert.Contains(harness.Inbox.Requests, r => r.Channel == NotificationChannel.InApp && r.RecipientUserId == harness.Routing.ReviewersUserId && r.Locale == locale);
    }

    [Theory]
    [InlineData(true, true, "ar", 1, 1)]
    [InlineData(false, true, "en", 0, 1)]
    [InlineData(true, false, "en", 1, 0)]
    [InlineData(false, false, "ar", 0, 0)]
    public async Task OrderGroupPlaced_RespectsBuyerPreferences_ForChannelsAndLocale(
        bool emailEnabled,
        bool inAppEnabled,
        string locale,
        int expectedEmails,
        int expectedInApp)
    {
        TestHarness harness = new();
        Guid buyerId = Guid.CreateVersion7(harness.Clock.GetUtcNow());
        harness.Identity.AddUser(buyerId, "buyer@orbit.example", "Layla");
        await harness.Preferences.UpsertAsync(buyerId, emailEnabled, inAppEnabled, locale, TestContext.Current.CancellationToken);

        OrderGroupPlacedIntegrationEvent evt = new(
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            harness.Clock.GetUtcNow(),
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            buyerId,
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            null,
            25000,
            "EGP",
            [Guid.CreateVersion7(harness.Clock.GetUtcNow())],
            [Guid.CreateVersion7(harness.Clock.GetUtcNow())]);

        OnOrderGroupPlacedHandler handler = new(harness.ConsumerDispatcher);
        await handler.HandleAsync(CreateContext(evt, OrderingEventTypes.OrderGroupPlaced), TestContext.Current.CancellationToken);

        Assert.Equal(expectedEmails, harness.EmailSender.Sent.Count);
        Assert.Equal(expectedInApp, harness.Inbox.Requests.Count(r => r.Channel == NotificationChannel.InApp));

        if (expectedEmails == 1)
        {
            Assert.Equal(locale, harness.EmailSender.Sent[0].Locale);
            Assert.Equal("buyer@orbit.example", harness.EmailSender.Sent[0].ToAddress);
        }

        if (expectedInApp == 1)
        {
            Assert.Equal(locale, harness.Inbox.Requests.Single(r => r.Channel == NotificationChannel.InApp).Locale);
        }
    }

    [Fact]
    public async Task ReconciliationDiscrepancyFound_DispatchesAlertToFinanceRespectingPreferences()
    {
        TestHarness harness = new();
        await harness.Preferences.UpsertAsync(
            harness.Routing.FinanceUserId,
            emailEnabled: true,
            inAppEnabled: true,
            preferredLocale: "en",
            TestContext.Current.CancellationToken);

        ReconciliationDiscrepancyFoundIntegrationEvent evt = new(
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            harness.Clock.GetUtcNow(),
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            new DateOnly(2026, 12, 6),
            "Paymob",
            "EGP",
            DiscrepancyCount: 3,
            LedgerNetMinorUnits: 100_000,
            ProviderNetMinorUnits: 99_500,
            TotalAbsoluteVarianceMinorUnits: 500);

        OnReconciliationDiscrepancyFoundHandler handler = new(harness.ConsumerDispatcher);
        await handler.HandleAsync(CreateContext(evt, PaymentsEventTypes.ReconciliationDiscrepancyFound), TestContext.Current.CancellationToken);

        EmailMessage email = Assert.Single(harness.EmailSender.Sent);
        Assert.Equal(harness.Routing.FinanceEmail, email.ToAddress);
        Assert.Contains("Paymob", email.Subject, StringComparison.Ordinal);
        Assert.Contains("3", email.HtmlBody, StringComparison.Ordinal);
        Assert.Single(harness.Inbox.Requests, r => r.Channel == NotificationChannel.InApp && r.RecipientUserId == harness.Routing.FinanceUserId);
    }

    [Fact]
    public async Task SecurityAuthEvents_BypassEmailOptOut_WhileHonoringLocaleAndInAppPreference()
    {
        TestHarness harness = new();
        Guid userId = Guid.CreateVersion7(harness.Clock.GetUtcNow());
        harness.Identity.AddUser(userId, "sec@orbit.example", "Tarek");
        await harness.Preferences.UpsertAsync(userId, emailEnabled: false, inAppEnabled: false, preferredLocale: "ar", TestContext.Current.CancellationToken);

        UserRegisteredIntegrationEvent regEvt = new(
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            harness.Clock.GetUtcNow(),
            userId,
            "kc-sub-1",
            "sec@orbit.example");

        await new OnUserRegisteredHandler(harness.ConsumerDispatcher)
            .HandleAsync(CreateContext(regEvt, NotificationEventTypes.UserRegistered), TestContext.Current.CancellationToken);

        SecurityIncidentRaisedIntegrationEvent secEvt = new(
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            harness.Clock.GetUtcNow(),
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            userId,
            null,
            "High",
            "RefreshTokenReuse",
            "Token reuse detected");

        await new OnSecurityIncidentRaisedHandler(harness.ConsumerDispatcher)
            .HandleAsync(CreateContext(secEvt, NotificationEventTypes.SecurityIncidentRaised), TestContext.Current.CancellationToken);

        Assert.Equal(2, harness.EmailSender.Sent.Count);
        Assert.All(harness.EmailSender.Sent, m => Assert.Equal("ar", m.Locale));
        Assert.DoesNotContain(harness.Inbox.Requests, r => r.Channel == NotificationChannel.InApp);
    }

    [Fact]
    public async Task AllRemainingR1Consumers_AndGdprErasure_DispatchAndErasePreferences()
    {
        TestHarness harness = new();
        Guid userId = Guid.CreateVersion7(harness.Clock.GetUtcNow());
        Guid storeId = Guid.CreateVersion7(harness.Clock.GetUtcNow());
        harness.Identity.AddUser(userId, "member@orbit.example", "Nour");
        harness.Vendors.AddStore(storeId, "Nile Mart", "vendor@nile.example");
        await harness.Preferences.UpsertAsync(userId, true, true, "en", TestContext.Current.CancellationToken);

        DateTimeOffset now = harness.Clock.GetUtcNow();
        CancellationToken ct = TestContext.Current.CancellationToken;

        await new OnEmailVerifiedHandler(harness.ConsumerDispatcher).HandleAsync(
            CreateContext(new EmailVerifiedIntegrationEvent(Guid.CreateVersion7(now), now, userId, "member@orbit.example"), NotificationEventTypes.EmailVerified), ct);
        await new OnVendorApprovedHandler(harness.ConsumerDispatcher).HandleAsync(
            CreateContext(new VendorApprovedIntegrationEvent(Guid.CreateVersion7(now), now, storeId, userId, Guid.CreateVersion7(now), "Nile Mart"), VendorEventTypes.VendorApproved), ct);
        await new OnVendorRejectedHandler(harness.ConsumerDispatcher).HandleAsync(
            CreateContext(new VendorRejectedIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), userId, "Missing tax card"), VendorEventTypes.VendorRejected), ct);
        await new OnVendorSuspendedHandler(harness.ConsumerDispatcher).HandleAsync(
            CreateContext(new VendorSuspendedIntegrationEvent(Guid.CreateVersion7(now), now, storeId, "Policy breach"), VendorEventTypes.VendorSuspended), ct);
        await new OnOrderConfirmedHandler(harness.ConsumerDispatcher).HandleAsync(
            CreateContext(new OrderConfirmedIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), userId, storeId), OrderingEventTypes.OrderConfirmed), ct);
        await new OnOrderShippedHandler(harness.ConsumerDispatcher).HandleAsync(
            CreateContext(new OrderShippedIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), userId, storeId, Guid.CreateVersion7(now)), OrderingEventTypes.OrderShipped), ct);
        await new OnOrderCancelledHandler(harness.ConsumerDispatcher).HandleAsync(
            CreateContext(new OrderCancelledIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), userId, storeId, 5000, "EGP", "Buyer request"), OrderingEventTypes.OrderCancelled), ct);
        await new OnPaymentFailedHandler(harness.ConsumerDispatcher).HandleAsync(
            CreateContext(new PaymentFailedIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), userId, "Insufficient funds", "Paymob", null), PaymentsEventTypes.PaymentFailed), ct);
        await new OnRefundIssuedHandler(harness.ConsumerDispatcher).HandleAsync(
            CreateContext(new RefundIssuedIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), Guid.CreateVersion7(now), userId, 5000, 5000, "EGP", "Cancelled", "Paymob", "tx-1"), PaymentsEventTypes.RefundIssued), ct);
        await new OnStockLowHandler(harness.ConsumerDispatcher).HandleAsync(
            CreateContext(new StockLowIntegrationEvent(Guid.CreateVersion7(now), now, Guid.CreateVersion7(now), storeId, Guid.CreateVersion7(now), Available: 2, Threshold: 5), InventoryEventTypes.StockLow), ct);

        Assert.Equal(10, harness.EmailSender.Sent.Count);

        await new OnUserDeletionRequestedHandler(harness.Preferences).HandleAsync(
            CreateContext(new UserDeletionRequestedIntegrationEvent(Guid.CreateVersion7(now), now, userId, now.AddDays(30)), NotificationEventTypes.UserDeletionRequested), ct);
        Assert.Null(await harness.Preferences.FindByUserIdAsync(userId, ct));

        await harness.Preferences.UpsertAsync(userId, true, true, "ar", ct);
        await new OnUserAnonymizedHandler(harness.Preferences).HandleAsync(
            CreateContext(new UserAnonymizedIntegrationEvent(Guid.CreateVersion7(now), now, userId), NotificationEventTypes.UserAnonymized), ct);
        Assert.Null(await harness.Preferences.FindByUserIdAsync(userId, ct));
    }

    [Fact]
    public async Task UserAnonymized_ErasesNotificationRequestPii_WhilePreservingAuditIds_AndLeavesOtherUsersIntact()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestHarness harness = new();
        Guid targetUserId = Guid.CreateVersion7(harness.Clock.GetUtcNow());
        Guid otherUserId = Guid.CreateVersion7(harness.Clock.GetUtcNow());

        NotificationRequest targetEmail = NotificationRequest.Create(
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            NotificationChannel.Email,
            targetUserId,
            "salma.pii@orbit.example",
            "ar",
            TemplateKeys.VerifyEmail,
            "Verify salma.pii@orbit.example",
            "Hello Salma",
            harness.Clock).Value;
        NotificationRequest otherEmail = NotificationRequest.Create(
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            NotificationChannel.Email,
            otherUserId,
            "omar.keep@orbit.example",
            "en",
            TemplateKeys.VerifyEmail,
            "Verify omar.keep@orbit.example",
            "Hello Omar",
            harness.Clock).Value;

        await harness.Inbox.AddRequestsAsync([targetEmail, otherEmail], ct);
        await harness.Preferences.UpsertAsync(targetUserId, true, true, "ar", ct);

        DateTimeOffset now = harness.Clock.GetUtcNow();
        await new OnUserAnonymizedHandler(harness.Preferences, harness.Inbox).HandleAsync(
            CreateContext(new UserAnonymizedIntegrationEvent(Guid.CreateVersion7(now), now, targetUserId), NotificationEventTypes.UserAnonymized),
            ct);

        Assert.Null(await harness.Preferences.FindByUserIdAsync(targetUserId, ct));
        Assert.Equal("ANONYMIZED", targetEmail.RecipientAddress);
        Assert.Equal("ANONYMIZED", targetEmail.Subject);
        Assert.Equal("ANONYMIZED", targetEmail.Body);
        Assert.NotEqual(Guid.Empty, targetEmail.SourceEventId);
        Assert.Equal(targetUserId, targetEmail.RecipientUserId);

        Assert.Equal("omar.keep@orbit.example", otherEmail.RecipientAddress);
        Assert.Equal("Verify omar.keep@orbit.example", otherEmail.Subject);
    }

    [Fact]
    public void PreferenceUpdate_NormalizesLocaleAndAdvancesTimestamp()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        Result<Preference> created = Preference.CreateDefault(Guid.CreateVersion7(clock.GetUtcNow()), "en", clock);
        Assert.True(created.IsSuccess);

        clock.Advance(TimeSpan.FromHours(1));
        created.Value.Update(emailEnabled: false, inAppEnabled: true, preferredLocale: "ar-EG", clock);

        Assert.False(created.Value.EmailEnabled);
        Assert.True(created.Value.InAppEnabled);
        Assert.Equal("ar", created.Value.PreferredLocale);
        Assert.Equal(clock.GetUtcNow(), created.Value.UpdatedAtUtc);
    }

    [Fact]
    public async Task ActiveConsumerTransaction_SkipsDuplicateInboxInsert_AndDefersRetryToPostCommit()
    {
        FakeConsumerTransactionAccessor txAccessor = new(hasActiveTransaction: true);
        RecordingPostCommitScheduler postCommit = new();
        TestHarness harness = new(emailFailures: 1, txAccessor: txAccessor, postCommitScheduler: postCommit);

        Guid eventId = Guid.CreateVersion7(harness.Clock.GetUtcNow());
        // Pre-seed inbox as RabbitMqConsumerHost's TransactionalInboxGate does before invoking handlers.
        await harness.Inbox.TryRecordInboxEventAsync(eventId, VendorEventTypes.VendorApplicationSubmitted, "agg", "{}", TestContext.Current.CancellationToken);

        VendorApplicationSubmittedIntegrationEvent evt = new(
            eventId,
            harness.Clock.GetUtcNow(),
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            Guid.CreateVersion7(harness.Clock.GetUtcNow()),
            "Alexandria Books");

        await new OnVendorApplicationSubmittedHandler(harness.ConsumerDispatcher)
            .HandleAsync(CreateContext(evt, VendorEventTypes.VendorApplicationSubmitted), TestContext.Current.CancellationToken);

        Assert.Equal(1, harness.EmailSender.Attempts);
        Assert.Empty(harness.RetryScheduler.Scheduled);
        Assert.Single(postCommit.Actions);

        await postCommit.FlushAsync(TestContext.Current.CancellationToken);
        Assert.Single(harness.RetryScheduler.Scheduled);
    }

    [Fact]
    public void AddNotificationsConsumers_WiresAllFiveQueuesAndResolvesEveryRegisteredEventHandler()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddNotificationsModule("Host=localhost;Database=orbit_test;Username=orbit;Password=orbit");
        services.AddNotificationsConsumers();

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterNotificationsConsumedEvents();

        using ServiceProvider sp = services.BuildServiceProvider();
        IReadOnlyList<ConsumerQueueRegistration> queues = [.. sp.GetServices<ConsumerQueueRegistration>()];
        Assert.Equal(6, queues.Count);

        using IServiceScope scope = sp.CreateScope();
        foreach ((IntegrationEventTypeKey key, Type payloadType) in registry.Registrations)
        {
            Type handlerType = typeof(IIntegrationEventHandler<>).MakeGenericType(payloadType);
            Assert.NotNull(scope.ServiceProvider.GetService(handlerType));
            Assert.Contains(queues, q => q.RoutingKeys.Contains(key.EventType, StringComparer.Ordinal));
        }
    }

    private static ConsumeContext<TEvent> CreateContext<TEvent>(TEvent message, string eventType)
        where TEvent : class
    {
        Guid eventId = (Guid)typeof(TEvent).GetProperty("EventId")!.GetValue(message)!;
        DateTimeOffset occurredAt = (DateTimeOffset)typeof(TEvent).GetProperty("OccurredAt")!.GetValue(message)!;
        return new ConsumeContext<TEvent>(message, eventId, eventType, 1, occurredAt, eventId.ToString("D"), 1, null, null, null, 1, 0);
    }

    private sealed class TestHarness
    {
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        public InMemoryInboxStore Inbox { get; } = new();
        public InMemoryPreferenceStore Preferences { get; }
        public StubEmailSender EmailSender { get; }
        public RecordingRetryScheduler RetryScheduler { get; } = new();
        public StubIdentityApi Identity { get; } = new();
        public StubVendorsApi Vendors { get; } = new();
        public NotificationRoutingOptions Routing { get; } = new()
        {
            DefaultLocale = "en",
            ReviewersUserId = Guid.Parse("11111111-1111-7111-8111-111111111111"),
            ReviewersEmail = "reviewers@orbit.example",
            FinanceUserId = Guid.Parse("22222222-2222-7222-8222-222222222222"),
            FinanceEmail = "finance@orbit.example",
            SecurityUserId = Guid.Parse("33333333-3333-7333-8333-333333333333"),
            SecurityEmail = "security@orbit.example",
        };
        public NotificationConsumerDispatcher ConsumerDispatcher { get; }

        public TestHarness(
            int emailFailures = 0,
            IConsumerTransactionAccessor? txAccessor = null,
            IConsumerPostCommitScheduler? postCommitScheduler = null)
        {
            Preferences = new InMemoryPreferenceStore(Clock);
            EmailSender = new StubEmailSender(emailFailures);
            NotificationDispatchService dispatchService = new(
                Inbox,
                new LocalizedTemplateStore(),
                EmailSender,
                RetryScheduler,
                Options.Create(new NotificationRetryOptions()),
                Clock,
                NullLogger<NotificationDispatchService>.Instance,
                Preferences,
                txAccessor,
                postCommitScheduler);

            ConsumerDispatcher = new NotificationConsumerDispatcher(
                dispatchService,
                Options.Create(Routing),
                NullLogger<NotificationConsumerDispatcher>.Instance,
                Identity,
                Vendors);
        }
    }

    private sealed class StubEmailSender(int failuresBeforeSuccess) : IEmailSender
    {
        public int Attempts { get; private set; }
        public List<EmailMessage> Sent { get; } = [];

        public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Attempts++;
            if (Attempts <= failuresBeforeSuccess)
            {
                return Task.FromResult(EmailSendResult.Transient("SMTP temp fail"));
            }

            Sent.Add(message);
            return Task.FromResult(EmailSendResult.Sent());
        }
    }

    private sealed class RecordingRetryScheduler : INotificationRetryScheduler
    {
        public List<(NotificationRequestId RequestId, DateTimeOffset RunAtUtc)> Scheduled { get; } = [];

        public Task ScheduleRetryAsync(NotificationRequestId requestId, DateTimeOffset runAtUtc, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Scheduled.Add((requestId, runAtUtc));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingPostCommitScheduler : IConsumerPostCommitScheduler
    {
        public List<Func<CancellationToken, Task>> Actions { get; } = [];

        public void Enqueue(Func<CancellationToken, Task> action) => Actions.Add(action);

        public async Task FlushAsync(CancellationToken ct)
        {
            foreach (Func<CancellationToken, Task> action in Actions)
            {
                await action(ct);
            }
        }
    }

    private sealed class FakeConsumerTransactionAccessor(bool hasActiveTransaction) : IConsumerTransactionAccessor
    {
        public bool HasActiveTransaction => hasActiveTransaction;
        public string Schema => "notifications";
        public Task<int> ExecuteAsync(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<IEnumerable<T>> QueryAsync<T>(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default) => Task.FromResult(Enumerable.Empty<T>());
        public Task<T> QuerySingleAsync<T>(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, int? commandTimeout = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class InMemoryInboxStore : INotificationInboxStore, INotificationPiiEraser
    {
        private readonly HashSet<Guid> _events = [];
        public List<NotificationRequest> Requests { get; } = [];

        public Task<bool> TryRecordInboxEventAsync(Guid eventId, string eventType, string aggregateId, string payload, CancellationToken cancellationToken) =>
            Task.FromResult(_events.Add(eventId));

        public Task AddRequestsAsync(IReadOnlyList<NotificationRequest> requests, CancellationToken cancellationToken)
        {
            Requests.AddRange(requests);
            return Task.CompletedTask;
        }

        public Task<NotificationRequest?> FindByIdAsync(NotificationRequestId id, CancellationToken cancellationToken) =>
            Task.FromResult(Requests.FirstOrDefault(r => r.Id == id));

        public Task<IReadOnlyList<NotificationRequest>> ClaimDueFailedBatchAsync(DateTimeOffset asOfUtc, int batchSize, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NotificationRequest>>([]);

        public Task SaveChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<int> EraseByUserIdAsync(Guid userId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = 0;
            foreach (NotificationRequest request in Requests.Where(r => r.RecipientUserId == userId))
            {
                request.AnonymizePii();
                count++;
            }

            return Task.FromResult(count);
        }
    }

    private sealed class InMemoryPreferenceStore(TimeProvider clock) : INotificationPreferenceStore
    {
        private readonly Dictionary<Guid, Preference> _prefs = [];

        public Task<Preference?> FindByUserIdAsync(Guid userId, CancellationToken cancellationToken)
        {
            _prefs.TryGetValue(userId, out Preference? pref);
            return Task.FromResult(pref);
        }

        public Task<Result<Preference>> UpsertAsync(Guid userId, bool emailEnabled, bool inAppEnabled, string preferredLocale, CancellationToken cancellationToken)
        {
            if (_prefs.TryGetValue(userId, out Preference? existing))
            {
                existing.Update(emailEnabled, inAppEnabled, preferredLocale, clock);
                return Task.FromResult(Result.Success(existing));
            }

            Result<Preference> created = Preference.CreateDefault(userId, preferredLocale, clock);
            if (created.IsFailure)
            {
                return Task.FromResult(created);
            }

            created.Value.Update(emailEnabled, inAppEnabled, preferredLocale, clock);
            _prefs[userId] = created.Value;
            return Task.FromResult(created);
        }

        public Task DeleteByUserIdAsync(Guid userId, CancellationToken cancellationToken)
        {
            _prefs.Remove(userId);
            return Task.CompletedTask;
        }
    }

    private sealed class StubIdentityApi : IIdentityApi
    {
        private readonly Dictionary<Guid, UserProfileDto> _users = [];

        public void AddUser(Guid userId, string email, string displayName) =>
            _users[userId] = new UserProfileDto(userId, $"sub-{userId:N}", email, null, displayName, true, "Active", DateTimeOffset.UnixEpoch);

        public Task<UserProfileDto?> GetUserProfileAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(_users.GetValueOrDefault(userId));

        public Task<bool> IsEmailVerifiedAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> IsUserSuspendedAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<IReadOnlyList<string>> GetUserRolesAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class StubVendorsApi : IVendorsApi
    {
        private readonly Dictionary<Guid, StoreDto> _stores = [];

        public void AddStore(Guid storeId, string name, string supportEmail) =>
            _stores[storeId] = new StoreDto(storeId, Guid.Empty, name, name, "Active", null, null, supportEmail, null, DateTimeOffset.UnixEpoch);

        public Task<StoreDto?> GetStoreAsync(Guid storeId, CancellationToken cancellationToken) =>
            Task.FromResult(_stores.GetValueOrDefault(storeId));

        public Task<bool> IsStoreActiveAsync(Guid storeId, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> IsStoreMemberAsync(Guid storeId, Guid userId, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
