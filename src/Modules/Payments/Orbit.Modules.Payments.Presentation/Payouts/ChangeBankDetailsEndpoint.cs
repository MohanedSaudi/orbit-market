using System.Diagnostics;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Payments.Application.Payouts.ChangeBankDetails;

namespace Orbit.Modules.Payments.Presentation.Payouts;

internal static class ChangeBankDetailsEndpoint
{
    public static RouteHandlerBuilder MapChangeBankDetailsEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapPut("/vendors/{storeId:guid}/bank-details", HandleAsync)
            .WithName("ChangeVendorBankDetails")
            .RequireAuthorization(PaymentsPolicies.VendorBankDetailsStepUp)
            .RequireFailClosedRevocationCheck()
            .Produces<ChangeBankDetailsResponse>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> HandleAsync(
        Guid storeId,
        ChangeBankDetailsRequest request,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!PaymentsClaimsHelper.TryGetUserId(httpContext.User, out Guid userId))
        {
            return PaymentsClaimsHelper.UnauthenticatedProblem(httpContext);
        }

        ChangeBankDetailsCommand command = new(
            storeId,
            userId,
            request.AccountHolderName,
            request.BankName,
            request.Iban,
            request.SwiftBic,
            request.CurrencyCode);

        Result<ChangeBankDetailsResponse> result = await dispatcher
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
