using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Notifications;

namespace Orbit.Modules.Notifications.Tests;

public sealed class NotificationRequestTests
{
    private static readonly TimeSpan[] BackoffSchedule =
    [
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(10),
    ];

    [Fact]
    public void RecordTransientFailure_AdvancesExponentialBackoff_AndMarksPermanentlyFailedAtMaxAttempts()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        Result<NotificationRequest> created = NotificationRequest.Create(
            sourceEventId: Guid.CreateVersion7(clock.GetUtcNow()),
            channel: NotificationChannel.Email,
            recipientUserId: Guid.CreateVersion7(clock.GetUtcNow()),
            recipientAddress: "buyer@example.com",
            locale: "ar",
            templateKey: "user.registered.verify_email",
            subject: "تأكيد البريد الإلكتروني",
            body: "<p>مرحبا</p>",
            timeProvider: clock,
            maxAttempts: 3);

        Assert.True(created.IsSuccess);
        NotificationRequest request = created.Value;
        Assert.Equal(NotificationStatus.Pending, request.Status);
        Assert.Equal(0, request.AttemptCount);

        Assert.True(request.RecordTransientFailure("SMTP 421 busy", clock.GetUtcNow(), BackoffSchedule).IsSuccess);
        Assert.Equal(NotificationStatus.Failed, request.Status);
        Assert.Equal(1, request.AttemptCount);
        Assert.Equal(clock.GetUtcNow().AddSeconds(30), request.NextRetryAtUtc);

        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True(request.RecordTransientFailure("SMTP 450 temp", clock.GetUtcNow(), BackoffSchedule).IsSuccess);
        Assert.Equal(NotificationStatus.Failed, request.Status);
        Assert.Equal(2, request.AttemptCount);
        Assert.Equal(clock.GetUtcNow().AddMinutes(2), request.NextRetryAtUtc);

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True(request.RecordTransientFailure("SMTP timeout", clock.GetUtcNow(), BackoffSchedule).IsSuccess);
        Assert.Equal(NotificationStatus.PermanentlyFailed, request.Status);
        Assert.Equal(3, request.AttemptCount);
        Assert.Null(request.NextRetryAtUtc);
        Assert.Equal("SMTP timeout", request.LastError);
    }

    [Fact]
    public void MarkSent_TransitionsFromFailedToSent_AndClearsRetryMetadata()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        NotificationRequest request = NotificationRequest.Create(
            Guid.CreateVersion7(clock.GetUtcNow()),
            NotificationChannel.Email,
            Guid.CreateVersion7(clock.GetUtcNow()),
            "buyer@example.com",
            "en",
            "user.registered.verify_email",
            "Verify your email",
            "<p>Hello</p>",
            clock).Value;

        request.RecordTransientFailure("429 throttled", clock.GetUtcNow(), BackoffSchedule);
        clock.Advance(TimeSpan.FromSeconds(30));

        Result sent = request.MarkSent(clock.GetUtcNow());

        Assert.True(sent.IsSuccess);
        Assert.Equal(NotificationStatus.Sent, request.Status);
        Assert.Equal(clock.GetUtcNow(), request.SentAtUtc);
        Assert.Null(request.NextRetryAtUtc);
        Assert.Null(request.LastError);
    }

    [Fact]
    public void Create_RejectsEmptySourceEventId()
    {
        FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        Result<NotificationRequest> result = NotificationRequest.Create(
            Guid.Empty,
            NotificationChannel.Email,
            Guid.CreateVersion7(clock.GetUtcNow()),
            "buyer@example.com",
            "en",
            "user.registered.verify_email",
            "Verify",
            "Body",
            clock);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }
}
