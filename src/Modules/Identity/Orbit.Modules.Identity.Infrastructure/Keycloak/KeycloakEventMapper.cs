using System.Text.Json;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Abstractions;
using Orbit.Modules.Identity.Application.UserProfiles;
using Orbit.Modules.Identity.Application.UserProfiles.RegisterUserProfile;
using Orbit.Modules.Identity.Application.UserProfiles.VerifyEmail;

namespace Orbit.Modules.Identity.Infrastructure.Keycloak;

internal sealed class KeycloakEventMapper(TimeProvider timeProvider) : IKeycloakEventMapper
{
    public Result<KeycloakWebhookEnvelope> Parse(string rawBody)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return UserProfileApplicationErrors.InvalidWebhookPayload;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawBody);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return UserProfileApplicationErrors.InvalidWebhookPayload;
            }

            if (!root.TryGetProperty("id", out JsonElement idElement) ||
                idElement.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(idElement.GetString(), out Guid eventId) ||
                eventId == Guid.Empty)
            {
                return UserProfileApplicationErrors.InvalidWebhookPayload;
            }

            if (!root.TryGetProperty("type", out JsonElement typeElement) ||
                typeElement.ValueKind != JsonValueKind.String)
            {
                return UserProfileApplicationErrors.InvalidWebhookPayload;
            }

            string? eventType = typeElement.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(eventType))
            {
                return UserProfileApplicationErrors.InvalidWebhookPayload;
            }

            DateTimeOffset occurredAt = timeProvider.GetUtcNow();
            if (root.TryGetProperty("time", out JsonElement timeElement) &&
                timeElement.ValueKind == JsonValueKind.Number &&
                timeElement.TryGetInt64(out long epochMs))
            {
                occurredAt = DateTimeOffset.FromUnixTimeMilliseconds(epochMs);
            }

            string? userId = TryGetString(root, "userId");
            string? email = null;
            string? displayName = null;
            string? phoneNumber = null;

            if (root.TryGetProperty("details", out JsonElement details) &&
                details.ValueKind == JsonValueKind.Object)
            {
                email = TryGetString(details, "email") ?? TryGetString(details, "username");
                phoneNumber = TryGetString(details, "phone_number");

                string? firstName = TryGetString(details, "first_name");
                string? lastName = TryGetString(details, "last_name");
                displayName = CombineDisplayName(firstName, lastName);
            }

            return Result.Success(new KeycloakWebhookEnvelope(
                eventId,
                eventType,
                occurredAt,
                userId,
                email,
                displayName,
                phoneNumber,
                rawBody));
        }
        catch (JsonException)
        {
            return UserProfileApplicationErrors.InvalidWebhookPayload;
        }
        catch (ArgumentOutOfRangeException)
        {
            return UserProfileApplicationErrors.InvalidWebhookPayload;
        }
    }

    public IBaseCommand? MapToCommand(KeycloakWebhookEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        if (string.Equals(envelope.EventType, "REGISTER", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(envelope.UserId) || string.IsNullOrWhiteSpace(envelope.Email))
            {
                return null;
            }

            return new RegisterUserProfileCommand(
                Email: envelope.Email,
                Password: null,
                DisplayName: envelope.DisplayName,
                PhoneNumber: envelope.PhoneNumber,
                KeycloakSubjectId: envelope.UserId,
                IsFromWebhook: true);
        }

        if (string.Equals(envelope.EventType, "VERIFY_EMAIL", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(envelope.UserId))
            {
                return null;
            }

            return new VerifyEmailCommand(envelope.UserId);
        }

        return null;
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? text = value.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static string? CombineDisplayName(string? firstName, string? lastName)
    {
        if (firstName is null && lastName is null)
        {
            return null;
        }

        return string.Join(' ', new[] { firstName, lastName }.Where(static part => !string.IsNullOrWhiteSpace(part)));
    }
}
