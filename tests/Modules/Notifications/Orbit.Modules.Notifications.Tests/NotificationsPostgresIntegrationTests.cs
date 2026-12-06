using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Notifications;
using Orbit.Modules.Notifications.Channels;
using Orbit.Modules.Notifications.Jobs;
using Orbit.Modules.Notifications.Persistence;
using Orbit.Modules.Notifications.Rendering;

using Testcontainers.PostgreSql;

namespace Orbit.Modules.Notifications.Tests;

[Trait("Category", "Integration")]
public sealed class NotificationsPostgresIntegrationTests
{
    [Fact]
    public async Task InitialMigration_EnforcesInboxDeduplication_AndClaimsDueFailedBatchWithSkipLocked()
    {
        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
        await postgres.StartAsync(TestContext.Current.CancellationToken);

        string connectionString = postgres.GetConnectionString();
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 14, 0, 0, TimeSpan.Zero));
        CountingEmailSender emailSender = new(failFirstAttempt: true);

        ServiceCollection services = new();
        services.AddSingleton<TimeProvider>(clock);
        services.AddLogging();
        services.AddNotificationsModule(connectionString);
        services.AddSingleton<IEmailSender>(emailSender);

        await using ServiceProvider sp = services.BuildServiceProvider();

        await using (AsyncServiceScope migrateScope = sp.CreateAsyncScope())
        {
            NotificationsDbContext db = migrateScope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        }

        Guid eventId = Guid.CreateVersion7(clock.GetUtcNow());
        NotificationEventInput input = new(
            EventId: eventId,
            EventType: "identity.user_registered.v1",
            RecipientUserId: Guid.CreateVersion7(clock.GetUtcNow()),
            RecipientEmail: "integration@orbit.example",
            Locale: "ar",
            TemplateKey: TemplateKeys.VerifyEmail,
            Tokens: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["name"] = "سارة",
                ["verificationUrl"] = "https://orbit.example/verify?t=xyz",
            });

        await using (AsyncServiceScope scope1 = sp.CreateAsyncScope())
        {
            NotificationDispatchService dispatcher = scope1.ServiceProvider.GetRequiredService<NotificationDispatchService>();
            Result<NotificationDispatchResult> first = await dispatcher.DispatchAsync(input, TestContext.Current.CancellationToken);
            Assert.True(first.IsSuccess);
            Assert.Equal(NotificationDispatchOutcome.ScheduledForRetry, first.Value.Outcome);

            Result<NotificationDispatchResult> duplicate = await dispatcher.DispatchAsync(input, TestContext.Current.CancellationToken);
            Assert.True(duplicate.IsSuccess);
            Assert.Equal(NotificationDispatchOutcome.DuplicateSkipped, duplicate.Value.Outcome);
        }

        Assert.Equal(1, emailSender.Attempts);

        clock.Advance(TimeSpan.FromSeconds(35));
        RetryFailedNotificationsJob retryJob = sp.GetRequiredService<RetryFailedNotificationsJob>();
        RetryFailedNotificationsJobResult retryResult = await retryJob.ExecuteAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, retryResult.SentCount);
        Assert.Equal(2, emailSender.Attempts);
    }

    private sealed class CountingEmailSender(bool failFirstAttempt) : IEmailSender
    {
        public int Attempts { get; private set; }

        public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Attempts++;
            return Task.FromResult(
                failFirstAttempt && Attempts == 1
                    ? EmailSendResult.Transient("SMTP 421 busy")
                    : EmailSendResult.Sent());
        }
    }
}
