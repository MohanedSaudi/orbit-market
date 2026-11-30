using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Application.Abstractions;

internal sealed record KeycloakWebhookEnvelope(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredAt,
    string? UserId,
    string? Email,
    string? DisplayName,
    string? PhoneNumber,
    string RawPayload,
    string? SessionId = null,
    string? IpAddress = null,
    string? Error = null,
    string? CredentialType = null,
    string? Reason = null);

internal sealed record WebhookValidationOutcome(bool IsValid, Error? Error)
{
    public static WebhookValidationOutcome Valid { get; } = new(true, null);

    public static WebhookValidationOutcome Invalid(Error error) => new(false, error);
}

internal interface IKeycloakWebhookValidator
{
    string SignatureHeaderName { get; }

    string TimestampHeaderName { get; }

    WebhookValidationOutcome ValidateSignature(
        string rawBody,
        string? signatureHeader,
        string? timestampHeader);

    Task<bool> TryAcquireEventAsync(
        KeycloakWebhookEnvelope envelope,
        CancellationToken cancellationToken);
}

internal interface IKeycloakEventMapper
{
    Result<KeycloakWebhookEnvelope> Parse(string rawBody);

    IBaseCommand? MapToCommand(KeycloakWebhookEnvelope envelope);
}
