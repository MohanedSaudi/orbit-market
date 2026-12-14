using System.Diagnostics;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Payments.Application.Commission.SetCategoryCommissionRate;

namespace Orbit.Modules.Payments.Presentation.Commission;

internal sealed record SetCategoryCommissionRateRequest(
    string? CategoryName,
    decimal BaseRate,
    long MinItemFeeMinorUnits = 0,
    string CurrencyCode = "EGP");

internal static class SetCategoryCommissionRateEndpoint
{
    public static RouteHandlerBuilder MapSetCategoryCommissionRateEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapPut("/commissions/categories/{categoryId:guid}", HandleAsync)
            .WithName("SetCategoryCommissionRate")
            .RequireAuthorization(PaymentsPolicies.FinanceOfficer)
            .RequireFailClosedRevocationCheck()
            .Produces<SetCategoryCommissionRateResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> HandleAsync(
        Guid categoryId,
        SetCategoryCommissionRateRequest request,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!PaymentsClaimsHelper.TryGetUserId(httpContext.User, out Guid actorId))
        {
            return PaymentsClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        SetCategoryCommissionRateCommand command = new(
            categoryId,
            request.CategoryName,
            request.BaseRate,
            request.MinItemFeeMinorUnits,
            request.CurrencyCode,
            actorId);

        Result<SetCategoryCommissionRateResponse> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        return Results.Ok(result.Value);
    }
}
