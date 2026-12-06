using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Notifications.Consumers;

public sealed class NotificationRoutingOptions
{
    public const string SectionName = "Notifications:Routing";

    public string DefaultLocale { get; init; } = "ar";

    public string VerificationBaseUrl { get; init; } = "https://orbit.local/verify-email";

    public Guid ReviewersUserId { get; init; } = Guid.Parse("01900000-0000-7000-8000-000000000001");

    public string ReviewersEmail { get; init; } = "vendor-reviewers@orbit.local";

    public Guid FinanceUserId { get; init; } = Guid.Parse("01900000-0000-7000-8000-000000000002");

    public string FinanceEmail { get; init; } = "finance@orbit.local";

    public Guid SecurityUserId { get; init; } = Guid.Parse("01900000-0000-7000-8000-000000000003");

    public string SecurityEmail { get; init; } = "security@orbit.local";
}

internal static class NotificationEventTypes
{
    public const string UserRegistered = "identity.user-registered";
    public const string EmailVerified = "identity.email-verified";
    public const string SecurityIncidentRaised = "identity.security-incident-raised";
    public const string UserDeletionRequested = "identity.user-deletion-requested";
    public const string UserAnonymized = "identity.user-anonymized";
}

internal sealed class NotificationConsumerDispatcher(
    NotificationDispatchService dispatchService,
    IOptions<NotificationRoutingOptions> routingOptions,
    ILogger<NotificationConsumerDispatcher> logger,
    IIdentityApi? identityApi = null,
    IVendorsApi? vendorsApi = null)
{
    public NotificationRoutingOptions Routing => routingOptions.Value;

    public static string FormatMinorUnits(long minorUnits) =>
        (minorUnits / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    public async Task DispatchToUserAsync(
        Guid eventId,
        string eventType,
        Guid userId,
        string? knownEmail,
        string templateKey,
        IReadOnlyDictionary<string, string> tokens,
        CancellationToken cancellationToken,
        bool bypassEmailOptOut = false)
    {
        if (eventId == Guid.Empty || userId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                $"Event '{eventType}' contains an empty EventId or UserId.");
        }

        string? email = knownEmail;
        if (string.IsNullOrWhiteSpace(email) && identityApi is not null)
        {
            UserProfileDto? profile = await identityApi
                .GetUserProfileAsync(userId, cancellationToken)
                .ConfigureAwait(false);
            email = profile?.Email;
        }

        await DispatchCoreAsync(
            eventId,
            eventType,
            userId,
            email ?? string.Empty,
            templateKey,
            tokens,
            bypassEmailOptOut,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task DispatchToStoreAsync(
        Guid eventId,
        string eventType,
        Guid storeId,
        string templateKey,
        Func<string, IReadOnlyDictionary<string, string>> tokenFactory,
        CancellationToken cancellationToken)
    {
        if (eventId == Guid.Empty || storeId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                $"Event '{eventType}' contains an empty EventId or StoreId.");
        }

        StoreDto? store = vendorsApi is not null
            ? await vendorsApi.GetStoreAsync(storeId, cancellationToken).ConfigureAwait(false)
            : null;

        string storeName = string.IsNullOrWhiteSpace(store?.Name) ? storeId.ToString("D") : store.Name;
        IReadOnlyDictionary<string, string> tokens = tokenFactory(storeName);

        await DispatchCoreAsync(
            eventId,
            eventType,
            storeId,
            store?.SupportEmail ?? string.Empty,
            templateKey,
            tokens,
            bypassEmailOptOut: false,
            cancellationToken).ConfigureAwait(false);
    }

    public Task DispatchToTeamAsync(
        Guid eventId,
        string eventType,
        Guid teamUserId,
        string teamEmail,
        string templateKey,
        IReadOnlyDictionary<string, string> tokens,
        CancellationToken cancellationToken)
    {
        if (eventId == Guid.Empty || teamUserId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException(
                $"Event '{eventType}' contains an empty EventId or team recipient ID.");
        }

        return DispatchCoreAsync(
            eventId,
            eventType,
            teamUserId,
            teamEmail,
            templateKey,
            tokens,
            bypassEmailOptOut: false,
            cancellationToken);
    }

    private async Task DispatchCoreAsync(
        Guid eventId,
        string eventType,
        Guid recipientUserId,
        string recipientEmail,
        string templateKey,
        IReadOnlyDictionary<string, string> tokens,
        bool bypassEmailOptOut,
        CancellationToken cancellationToken)
    {
        using Activity? activity = NotificationsTelemetry.ActivitySource.StartActivity("notifications.consumer.dispatch");
        activity?.SetTag("orbit.notifications.event_type", eventType);
        activity?.SetTag("orbit.notifications.template_key", templateKey);

        NotificationEventInput input = new(
            EventId: eventId,
            EventType: eventType,
            RecipientUserId: recipientUserId,
            RecipientEmail: recipientEmail,
            Locale: routingOptions.Value.DefaultLocale,
            TemplateKey: templateKey,
            Tokens: tokens,
            IncludeInApp: true,
            IncludeEmail: true,
            ApplyUserPreferences: true,
            BypassEmailOptOut: bypassEmailOptOut);

        Result<NotificationDispatchResult> result = await dispatchService
            .DispatchAsync(input, cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            NotificationsTelemetry.ConsumerDispatchSkipped(logger, eventId, eventType, result.Error.Description);
            throw new NonRetryableIntegrationEventException(
                $"Failed to dispatch notification for '{eventType}': {result.Error.Code} - {result.Error.Description}");
        }

        NotificationsTelemetry.EventsConsumed.Add(
            1,
            new KeyValuePair<string, object?>("event_type", eventType),
            new KeyValuePair<string, object?>("outcome", result.Value.Outcome.ToString()));
    }
}
