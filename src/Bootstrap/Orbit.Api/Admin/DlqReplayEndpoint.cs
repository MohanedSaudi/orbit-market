using System.Diagnostics;
using System.Security.Claims;

using FluentValidation;
using FluentValidation.Results;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Identity.Presentation;

namespace Orbit.Api.Admin;

public static class AdminEndpoints
{
    public static IServiceCollection AddAdminDlqReplay(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IValidator<DlqReplayRequest>, DlqReplayRequestValidator>();
        services.TryAddSingleton<IDlqReplayService, RabbitMqDlqReplayService>();

        return services;
    }

    public static RouteGroupBuilder MapAdminEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/admin")
            .WithTags("Admin")
            .RequireAuthorization(IdentityPolicies.AdminOnly)
            .RequireFailClosedRevocationCheck();

        group.MapDlqReplayEndpoint();
        return group;
    }
}

internal static class DlqReplayEndpoint
{
    public static RouteHandlerBuilder MapDlqReplayEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapPost("/dlq/replay", HandleAsync)
            .WithName("ReplayDeadLetterQueue")
            .RequireAuthorization(IdentityPolicies.AdminOnly)
            .RequireFailClosedRevocationCheck()
            .Produces<DlqReplayResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> HandleAsync(
        DlqReplayRequest request,
        ClaimsPrincipal user,
        IValidator<DlqReplayRequest> validator,
        IDlqReplayService replayService,
        TimeProvider timeProvider,
        ILogger<RabbitMqDlqReplayService> logger,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string? actorId = GetActorId(user);
        if (string.IsNullOrWhiteSpace(actorId))
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                Error.Unauthorized("Admin.Unauthenticated", "Authenticated admin subject claim is missing."),
                traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        ValidationResult validation = await validator
            .ValidateAsync(request, cancellationToken)
            .ConfigureAwait(false);
        if (!validation.IsValid)
        {
            Dictionary<string, IReadOnlyList<string>> errors = validation.Errors
                .GroupBy(static e => e.PropertyName, StringComparer.Ordinal)
                .ToDictionary(
                    static g => g.Key,
                    static g => (IReadOnlyList<string>)g.Select(static e => e.ErrorMessage).ToArray(),
                    StringComparer.Ordinal);

            Error validationError = Error.Validation(
                "Admin.InvalidDlqReplayRequest",
                "DLQ replay request validation failed.",
                errors);
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                validationError,
                traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        using Activity? activity = DlqReplayTelemetry.ActivitySource.StartActivity("admin.dlq.replay");
        activity?.SetTag("orbit.admin.actor_id", actorId);
        activity?.SetTag("orbit.admin.queue_name", request.QueueName.Trim());
        activity?.SetTag("orbit.admin.max_messages", request.MaxMessages);

        Result<DlqReplayResult> result = await replayService
            .ReplayAsync(
                new DlqReplayCommand(request.QueueName.Trim(), request.MaxMessages, actorId, request.Reason),
                cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            DlqReplayTelemetry.DlqReplayFailed(
                logger,
                actorId,
                request.QueueName.Trim(),
                result.Error.Code,
                result.Error.Description);

            ProblemDetails problem = ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
                instance: httpContext.Request.Path);
            if (string.Equals(result.Error.Code, "Admin.DlqBrokerUnavailable", StringComparison.Ordinal))
            {
                problem.Status = StatusCodes.Status503ServiceUnavailable;
            }

            return Results.Problem(problem);
        }

        DlqReplayResult replay = result.Value;
        DateTimeOffset replayedAt = timeProvider.GetUtcNow();

        foreach (ReplayedDlqMessageDto msg in replay.ReplayedMessages)
        {
            DlqReplayTelemetry.DlqMessageReplayedAudited(
                logger,
                actorId,
                replay.QueueName,
                msg.MessageId,
                msg.EventType ?? "unknown",
                msg.CorrelationId ?? string.Empty);
        }

        if (replay.ReplayedMessages.Count > 0)
        {
            DlqReplayTelemetry.DlqMessagesReplayed.Add(
                replay.ReplayedMessages.Count,
                new KeyValuePair<string, object?>("queue", replay.QueueName));
        }

        DlqReplayTelemetry.DlqReplayBatchAudited(
            logger,
            actorId,
            replay.QueueName,
            replay.DlqQueueName,
            replay.ReplayedMessages.Count,
            string.IsNullOrWhiteSpace(request.Reason) ? "none" : request.Reason.Trim());

        activity?.SetTag("orbit.admin.replayed_count", replay.ReplayedMessages.Count);

        return Results.Ok(new DlqReplayResponse(
            replay.QueueName,
            replay.DlqQueueName,
            actorId,
            replay.ReplayedMessages.Count,
            replayedAt,
            replay.ReplayedMessages));
    }

    private static string? GetActorId(ClaimsPrincipal user) =>
        user.FindFirst("user_id")?.Value
        ?? user.FindFirst("sub")?.Value
        ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
}
