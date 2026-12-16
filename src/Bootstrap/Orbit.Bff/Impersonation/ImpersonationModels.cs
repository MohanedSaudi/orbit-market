using System.Text.Json;

using Microsoft.AspNetCore.Authentication;

namespace Orbit.Bff.Impersonation;

internal static class ImpersonationConstants
{
    public const string TicketItemKey = "orbit.bff.impersonation";
    public const string ContextHttpItemKey = "orbit.bff.impersonation.context";
    public const string TokenHttpItemKey = "orbit.bff.impersonation.token";

    public const string TokenHeaderName = "X-Orbit-Impersonation-Token";
    public const string Issuer = "orbit-bff";
    public const string Audience = "orbit-api";

    public const string ActorIdClaim = "actor_id";
    public const string SubjectIdClaim = "subject_id";
    public const string SubjectUserIdClaim = "user_id";
    public const string ActorClaim = "act";
    public const string ImpersonationIdClaim = "impersonation_id";
    public const string ImpersonationExpiresAtClaim = "impersonation_expires_at";

    public static readonly string[] SpoofableHeaders =
    [
        TokenHeaderName,
        "X-Impersonation-Actor-Id",
        "X-Impersonation-Subject-Id",
        "X-Impersonation-Id",
    ];
}

internal sealed record ImpersonationContext(
    Guid ImpersonationId,
    Guid ActorUserId,
    string ActorSubjectId,
    Guid SubjectUserId,
    string SubjectKeycloakId,
    string? SubjectEmail,
    string? SubjectDisplayName,
    string Reason,
    DateTimeOffset StartedAt,
    DateTimeOffset ExpiresAt);

internal sealed record ImpersonationAuditEntry(
    Guid EventId,
    string EventType,
    Guid ImpersonationId,
    string ActorId,
    string SubjectId,
    string Method,
    string Path,
    int StatusCode,
    string Outcome,
    string? Detail,
    DateTimeOffset OccurredAt,
    string? TraceId);

internal static class ImpersonationTicketSerializer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static bool TryRead(AuthenticationTicket ticket, out ImpersonationContext? context)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        if (!ticket.Properties.Items.TryGetValue(ImpersonationConstants.TicketItemKey, out string? raw) ||
            string.IsNullOrWhiteSpace(raw))
        {
            context = null;
            return false;
        }

        try
        {
            context = JsonSerializer.Deserialize<ImpersonationContext>(raw, JsonOptions);
            return context is not null;
        }
        catch (JsonException)
        {
            context = null;
            return false;
        }
    }

    public static void Write(AuthenticationTicket ticket, ImpersonationContext context)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        ArgumentNullException.ThrowIfNull(context);

        ticket.Properties.Items[ImpersonationConstants.TicketItemKey] = JsonSerializer.Serialize(context, JsonOptions);
    }

    public static void Clear(AuthenticationTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        ticket.Properties.Items.Remove(ImpersonationConstants.TicketItemKey);
    }
}
