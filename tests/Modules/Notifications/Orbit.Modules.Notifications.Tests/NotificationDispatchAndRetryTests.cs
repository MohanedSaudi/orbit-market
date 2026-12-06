using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Notifications;
using Orbit.Modules.Notifications.Channels;
using Orbit.Modules.Notifications.Jobs;
using Orbit.Modules.Notifications.Rendering;

namespace Orbit.Modules.Notifications.Tests;

public sealed class NotificationDispatchAndRetryTests
{
    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public async Task TransientFailure_SchedulesHangfireRetryWithBackoff_AndSucceedsOnRetry(string locale)
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        InMemoryNotificationInboxStore store = new();
        RecordingRetryScheduler scheduler = new();
        FlakyEmailSender emailSender = new(failuresBeforeSuccess: 2);
        NotificationRetryOptions retryOptions = new()
        {
            MaxAttempts = 5,
            BackoffDelaysSeconds = [30, 120, 600],
        };

        ServiceCollection services = new();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<INotificationInboxStore>(store);
        services.AddSingleton<IEmailSender>(emailSender);
        services.AddSingleton<INotificationRetryScheduler>(scheduler);
        services.AddSingleton<ILocalizedTemplateStore>(new LocalizedTemplateStore());
        services.AddSingleton<IOptions<NotificationRetryOptions>>(Options.Create(retryOptions));
        services.AddScoped<NotificationDispatchService>();
        services.AddSingleton<RetryFailedNotificationsJob>();
        services.AddLogging();

        await using ServiceProvider sp = services.BuildServiceProvider();
        NotificationDispatchService dispatcher = sp.GetRequiredService<NotificationDispatchService>();
        RetryFailedNotificationsJob retryJob = sp.GetRequiredService<RetryFailedNotificationsJob>();

        Guid eventId = Guid.CreateVersion7(clock.GetUtcNow());
        NotificationEventInput input = new(
            EventId: eventId,
            EventType: "identity.user_registered.v1",
            RecipientUserId: Guid.CreateVersion7(clock.GetUtcNow()),
            RecipientEmail: "customer@example.com",
            Locale: locale,
            TemplateKey: TemplateKeys.VerifyEmail,
            Tokens: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["name"] = "Mona",
                ["verificationUrl"] = "https://orbit.example/verify?t=1",
            });

        // First attempt fails transiently -> backoff scheduled (+30s) + InApp inbox item created.
        Result<NotificationDispatchResult> first = await dispatcher.DispatchAsync(input, TestContext.Current.CancellationToken);
        Assert.True(first.IsSuccess);
        Assert.Equal(NotificationDispatchOutcome.ScheduledForRetry, first.Value.Outcome);
        Assert.NotNull(first.Value.InAppRequestId);
        Assert.Equal(clock.GetUtcNow().AddSeconds(30), first.Value.NextRetryAtUtc);
        Assert.Single(scheduler.Scheduled);
        Assert.Equal(1, emailSender.Attempts);

        // Before backoff elapses, recurring sweep skips it.
        clock.Advance(TimeSpan.FromSeconds(10));
        RetryFailedNotificationsJobResult earlySweep = await retryJob.ExecuteAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, earlySweep.ProcessedCount);
        Assert.Equal(1, emailSender.Attempts);

        // After 30s backoff elapses, retry #1 still fails transiently -> next backoff (+120s).
        clock.Advance(TimeSpan.FromSeconds(20));
        RetryFailedNotificationsJobResult secondAttempt = await retryJob.ExecuteAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, secondAttempt.ProcessedCount);
        Assert.Equal(1, secondAttempt.RescheduledCount);
        Assert.Equal(2, emailSender.Attempts);
        Assert.Equal(2, scheduler.Scheduled.Count);
        Assert.Equal(clock.GetUtcNow().AddSeconds(120), scheduler.Scheduled[1].RunAtUtc);

        // After 120s backoff elapses, retry #2 succeeds -> Sent.
        clock.Advance(TimeSpan.FromSeconds(120));
        RetryFailedNotificationsJobResult thirdAttempt = await retryJob.ExecuteAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, thirdAttempt.SentCount);
        Assert.Equal(3, emailSender.Attempts);

        NotificationRequest? emailRequest = await store.FindByIdAsync(first.Value.EmailRequestId!, TestContext.Current.CancellationToken);
        Assert.NotNull(emailRequest);
        Assert.Equal(NotificationStatus.Sent, emailRequest.Status);
    }

    [Fact]
    public async Task DuplicateEventId_NeverSendsDuplicateEmail()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        InMemoryNotificationInboxStore store = new();
        RecordingRetryScheduler scheduler = new();
        FlakyEmailSender emailSender = new(failuresBeforeSuccess: 0);
        NotificationDispatchService dispatcher = new(
            store,
            new LocalizedTemplateStore(),
            emailSender,
            scheduler,
            Options.Create(new NotificationRetryOptions()),
            clock,
            NullLogger<NotificationDispatchService>.Instance);

        Guid duplicateEventId = Guid.CreateVersion7(clock.GetUtcNow());
        NotificationEventInput input = new(
            EventId: duplicateEventId,
            EventType: "vendors.application_submitted.v1",
            RecipientUserId: Guid.CreateVersion7(clock.GetUtcNow()),
            RecipientEmail: "reviewer@orbit.example",
            Locale: "ar",
            TemplateKey: TemplateKeys.VendorApplicationSubmitted,
            Tokens: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["storeName"] = "متجر النيل",
                ["applicationId"] = "APP-101",
            });

        Result<NotificationDispatchResult> first = await dispatcher.DispatchAsync(input, TestContext.Current.CancellationToken);
        Result<NotificationDispatchResult> second = await dispatcher.DispatchAsync(input, TestContext.Current.CancellationToken);

        Assert.True(first.IsSuccess);
        Assert.Equal(NotificationDispatchOutcome.Sent, first.Value.Outcome);
        Assert.True(second.IsSuccess);
        Assert.Equal(NotificationDispatchOutcome.DuplicateSkipped, second.Value.Outcome);
        Assert.Equal(1, emailSender.Attempts);
    }

    [Fact]
    public async Task RetrySingleAsync_IsIdempotentAfterSent_AndSkipsBeforeBackoff()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        InMemoryNotificationInboxStore store = new();
        RecordingRetryScheduler scheduler = new();
        FlakyEmailSender emailSender = new(failuresBeforeSuccess: 1);

        ServiceCollection services = new();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<INotificationInboxStore>(store);
        services.AddSingleton<IEmailSender>(emailSender);
        services.AddSingleton<INotificationRetryScheduler>(scheduler);
        services.AddSingleton<ILocalizedTemplateStore>(new LocalizedTemplateStore());
        services.AddSingleton<IOptions<NotificationRetryOptions>>(Options.Create(new NotificationRetryOptions { BackoffDelaysSeconds = [30, 120] }));
        services.AddScoped<NotificationDispatchService>();
        services.AddSingleton<RetryFailedNotificationsJob>();
        services.AddLogging();

        await using ServiceProvider sp = services.BuildServiceProvider();
        NotificationDispatchService dispatcher = sp.GetRequiredService<NotificationDispatchService>();
        RetryFailedNotificationsJob retryJob = sp.GetRequiredService<RetryFailedNotificationsJob>();

        NotificationEventInput input = new(
            Guid.CreateVersion7(clock.GetUtcNow()),
            "identity.user_registered.v1",
            Guid.CreateVersion7(clock.GetUtcNow()),
            "buyer@example.com",
            "en",
            TemplateKeys.VerifyEmail,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["name"] = "Omar", ["verificationUrl"] = "https://orbit.example/v" });

        Result<NotificationDispatchResult> initial = await dispatcher.DispatchAsync(input, TestContext.Current.CancellationToken);
        Guid requestId = initial.Value.EmailRequestId!.Value;

        Assert.False(await retryJob.RetrySingleAsync(requestId, TestContext.Current.CancellationToken));
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True(await retryJob.RetrySingleAsync(requestId, TestContext.Current.CancellationToken));
        Assert.False(await retryJob.RetrySingleAsync(requestId, TestContext.Current.CancellationToken));
        Assert.Equal(2, emailSender.Attempts);
    }

    private sealed class FlakyEmailSender(int failuresBeforeSuccess) : IEmailSender
    {
        public int Attempts { get; private set; }

        public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Attempts++;
            return Task.FromResult(
                Attempts <= failuresBeforeSuccess
                    ? EmailSendResult.Transient($"Transient error #{Attempts}")
                    : EmailSendResult.Sent());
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

    private sealed class InMemoryNotificationInboxStore : INotificationInboxStore
    {
        private readonly HashSet<Guid> _processedEvents = [];
        private readonly Dictionary<NotificationRequestId, NotificationRequest> _requests = [];

        public Task<bool> TryRecordInboxEventAsync(
            Guid eventId,
            string eventType,
            string aggregateId,
            string payload,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_processedEvents.Add(eventId));
        }

        public Task AddRequestsAsync(IReadOnlyList<NotificationRequest> requests, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (NotificationRequest request in requests)
            {
                _requests[request.Id] = request;
            }

            return Task.CompletedTask;
        }

        public Task<NotificationRequest?> FindByIdAsync(NotificationRequestId id, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _requests.TryGetValue(id, out NotificationRequest? request);
            return Task.FromResult(request);
        }

        public Task<IReadOnlyList<NotificationRequest>> ClaimDueFailedBatchAsync(
            DateTimeOffset asOfUtc,
            int batchSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<NotificationRequest> due =
            [
                .. _requests.Values
                    .Where(r => r.Channel == NotificationChannel.Email
                                && r.Status == NotificationStatus.Failed
                                && r.NextRetryAtUtc <= asOfUtc)
                    .OrderBy(r => r.NextRetryAtUtc)
                    .Take(batchSize),
            ];
            return Task.FromResult(due);
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
    }
}
