using System.Diagnostics;
using System.Security.Claims;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Payments.Application.Disputes.GetChargeback;
using Orbit.Modules.Payments.Application.Disputes.OpenChargeback;
using Orbit.Modules.Payments.Application.Disputes.SubmitEvidence;
using Orbit.Modules.Payments.Application.Disputes.SupportRefunds;
using Orbit.Modules.Payments.Contracts.Dtos;

namespace Orbit.Modules.Payments.Presentation.Disputes;

internal sealed record OpenChargebackRequest(
    Guid PaymentIntentId,
    Guid SubOrderId,
    Guid VendorId,
    string ProviderName,
    string ProviderDisputeId,
    long DisputedAmountMinorUnits,
    string CurrencyCode,
    string ReasonCode,
    string Reason,
    DateTimeOffset? EvidenceDueAt);

internal sealed record SubmitEvidenceRequest(
    string EvidenceType,
    string Summary,
    string? DocumentUri);

internal sealed record RequestSupportRefundRequest(
    Guid SubOrderId,
    long RefundAmountMinorUnits,
    string CurrencyCode,
    string Reason);

internal sealed record DecideSupportRefundRequest(
    bool Approve,
    string? Note);

internal static class DisputeEndpoints
{
    public static RouteGroupBuilder MapDisputeEndpoints(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapPost("/disputes/chargebacks", OpenChargebackAsync)
            .WithName("OpenChargeback")
            .RequireAuthorization(PaymentsPolicies.FinanceOfficer)
            .RequireFailClosedRevocationCheck()
            .Produces<OpenChargebackResponse>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);

        group.MapPost("/disputes/chargebacks/{chargebackId:guid}/evidence", SubmitEvidenceAsync)
            .WithName("SubmitChargebackEvidence")
            .RequireAuthorization(PaymentsPolicies.DisputeOperator)
            .RequireFailClosedRevocationCheck()
            .Produces<SubmitEvidenceResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);

        group.MapGet("/disputes/chargebacks/{chargebackId:guid}", GetChargebackAsync)
            .WithName("GetChargeback")
            .RequireAuthorization(PaymentsPolicies.DisputeOperator)
            .RequireFailClosedRevocationCheck()
            .Produces<ChargebackDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

        group.MapPost("/disputes/support-refunds", RequestSupportRefundAsync)
            .WithName("RequestSupportRefund")
            .RequireAuthorization(PaymentsPolicies.SupportAgent)
            .RequireFailClosedRevocationCheck()
            .Produces<SupportRefundRequestDto>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);

        group.MapPost("/disputes/support-refunds/{supportRefundRequestId:guid}/decision", DecideSupportRefundAsync)
            .WithName("DecideSupportRefund")
            .RequireAuthorization(PaymentsPolicies.SupportRefundApprover)
            .RequireFailClosedRevocationCheck()
            .Produces<SupportRefundRequestDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);

        group.MapGet("/disputes/support-refunds/{supportRefundRequestId:guid}", GetSupportRefundAsync)
            .WithName("GetSupportRefund")
            .RequireAuthorization(PaymentsPolicies.DisputeOperator)
            .RequireFailClosedRevocationCheck()
            .Produces<SupportRefundRequestDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

        return group;
    }

    private static async Task<IResult> OpenChargebackAsync(
        OpenChargebackRequest request,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        OpenChargebackCommand command = new(
            request.PaymentIntentId,
            request.SubOrderId,
            request.VendorId,
            request.ProviderName,
            request.ProviderDisputeId,
            request.DisputedAmountMinorUnits,
            request.CurrencyCode,
            request.ReasonCode,
            request.Reason,
            request.EvidenceDueAt);

        Result<OpenChargebackResponse> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return ToProblem(result.Error, httpContext);
        }

        return Results.Created($"/api/v1/payments/disputes/chargebacks/{result.Value.ChargebackId:D}", result.Value);
    }

    private static async Task<IResult> SubmitEvidenceAsync(
        Guid chargebackId,
        SubmitEvidenceRequest request,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!PaymentsClaimsHelper.TryGetUserId(httpContext.User, out Guid userId))
        {
            return PaymentsClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        SubmitEvidenceCommand command = new(
            chargebackId,
            request.EvidenceType,
            request.Summary,
            request.DocumentUri,
            userId);

        Result<SubmitEvidenceResponse> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ToProblem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }

    private static async Task<IResult> GetChargebackAsync(
        Guid chargebackId,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        Result<ChargebackDto> result = await dispatcher
            .SendAsync(new GetChargebackQuery(chargebackId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ToProblem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }

    private static async Task<IResult> RequestSupportRefundAsync(
        RequestSupportRefundRequest request,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!PaymentsClaimsHelper.TryGetUserId(httpContext.User, out Guid userId))
        {
            return PaymentsClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        RequestSupportRefundCommand command = new(
            request.SubOrderId,
            request.RefundAmountMinorUnits,
            request.CurrencyCode,
            request.Reason,
            userId,
            ResolveActorRole(httpContext.User));

        Result<SupportRefundRequestDto> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return ToProblem(result.Error, httpContext);
        }

        return Results.Created(
            $"/api/v1/payments/disputes/support-refunds/{result.Value.SupportRefundRequestId:D}",
            result.Value);
    }

    private static async Task<IResult> DecideSupportRefundAsync(
        Guid supportRefundRequestId,
        DecideSupportRefundRequest request,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!PaymentsClaimsHelper.TryGetUserId(httpContext.User, out Guid userId))
        {
            return PaymentsClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        DecideSupportRefundCommand command = new(
            supportRefundRequestId,
            request.Approve,
            request.Note,
            userId,
            ResolveActorRole(httpContext.User));

        Result<SupportRefundRequestDto> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ToProblem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }

    private static async Task<IResult> GetSupportRefundAsync(
        Guid supportRefundRequestId,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        Result<SupportRefundRequestDto> result = await dispatcher
            .SendAsync(new GetSupportRefundQuery(supportRefundRequestId), cancellationToken)
            .ConfigureAwait(false);

        return result.IsFailure
            ? ToProblem(result.Error, httpContext)
            : Results.Ok(result.Value);
    }

    private static string ResolveActorRole(ClaimsPrincipal user)
    {
        if (user.IsInRole("Admin"))
        {
            return "Admin";
        }

        if (user.IsInRole("Finance"))
        {
            return "Finance";
        }

        if (user.IsInRole("SeniorSupport"))
        {
            return "SeniorSupport";
        }

        if (user.IsInRole("Support"))
        {
            return "Support";
        }

        return "Unknown";
    }

    private static IResult ToProblem(Error error, HttpContext httpContext) =>
        Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            error,
            traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
            instance: httpContext.Request.Path));
}
