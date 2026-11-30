using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Identity.Application.Observability;

internal static class IdentityTelemetry
{
    public const string ActivitySourceName = "Orbit.Identity";
    public const string MeterName = "Orbit.Identity";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    public static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> Registrations =
        Meter.CreateCounter<long>("orbit.identity.registrations", "{registration}", "User profile registrations by outcome.");

    public static readonly Counter<long> EmailVerifications =
        Meter.CreateCounter<long>("orbit.identity.email_verifications", "{verification}", "Email verification outcomes.");

    public static readonly Counter<long> ProfileReads =
        Meter.CreateCounter<long>("orbit.identity.profile_reads", "{read}", "User profile read queries by outcome.");

    public static readonly Counter<long> Webhooks =
        Meter.CreateCounter<long>("orbit.identity.webhooks", "{webhook}", "Keycloak webhook deliveries by outcome.");
}

internal static partial class IdentityLog
{
    [LoggerMessage(
        EventId = 4101,
        Level = LogLevel.Information,
        Message = "User profile '{UserId}' registered (unverified, source={Source}).")]
    public static partial void UserProfileRegistered(ILogger logger, Guid userId, string source);

    [LoggerMessage(
        EventId = 4102,
        Level = LogLevel.Information,
        Message = "Registration suppressed for already-existing account (anti-enumeration, source={Source}).")]
    public static partial void DuplicateRegistrationSuppressed(ILogger logger, string source);

    [LoggerMessage(
        EventId = 4103,
        Level = LogLevel.Information,
        Message = "User profile '{UserId}' email verified.")]
    public static partial void EmailVerified(ILogger logger, Guid userId);

    [LoggerMessage(
        EventId = 4104,
        Level = LogLevel.Debug,
        Message = "Email verification skipped because user profile '{UserId}' is already verified.")]
    public static partial void EmailAlreadyVerified(ILogger logger, Guid userId);

    [LoggerMessage(
        EventId = 4105,
        Level = LogLevel.Warning,
        Message = "Email verification failed because no user profile matched the Keycloak subject.")]
    public static partial void EmailVerificationProfileNotFound(ILogger logger);

    [LoggerMessage(
        EventId = 4106,
        Level = LogLevel.Warning,
        Message = "Keycloak webhook rejected ({Reason}).")]
    public static partial void WebhookRejected(ILogger logger, string reason);

    [LoggerMessage(
        EventId = 4107,
        Level = LogLevel.Information,
        Message = "Keycloak webhook event '{EventId}' ({EventType}) outcome: {Outcome}.")]
    public static partial void WebhookProcessed(ILogger logger, Guid eventId, string eventType, string outcome);
}
