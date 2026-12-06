using System.Diagnostics;
using System.Globalization;
using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Presentation.Security;
using Orbit.Modules.Payments.Application.Payouts.ExportVendorPayouts;

namespace Orbit.Modules.Payments.Presentation.Payouts;

internal static class ExportVendorPayoutsEndpoint
{
    public const string EligibleCountHeader = "X-Payout-Eligible-Count";
    public const string BlockedCoolingOffCountHeader = "X-Payout-Blocked-CoolingOff-Count";
    public const string MissingBankCountHeader = "X-Payout-Missing-Bank-Count";

    public static RouteHandlerBuilder MapExportVendorPayoutsEndpoint(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .MapGet("/payouts/export", HandleAsync)
            .WithName("ExportVendorPayoutsCsv")
            .RequireAuthorization(PaymentsPolicies.FinanceOfficer)
            .RequireFailClosedRevocationCheck()
            .Produces(StatusCodes.Status200OK, contentType: "text/csv")
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> HandleAsync(
        [FromQuery] string? currency,
        [FromQuery] DateTimeOffset? asOf,
        HttpContext httpContext,
        IDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        string currencyCode = string.IsNullOrWhiteSpace(currency) ? Currency.Egp.Code : currency.Trim();

        Result<ExportVendorPayoutsResponse> result = await dispatcher
            .SendAsync(new ExportVendorPayoutsQuery(currencyCode, asOf), cancellationToken)
            .ConfigureAwait(false);

        if (result.IsFailure)
        {
            return Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                result.Error,
                traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
                instance: httpContext.Request.Path));
        }

        ExportVendorPayoutsResponse export = result.Value;
        httpContext.Response.Headers.CacheControl = "no-store";
        httpContext.Response.Headers[EligibleCountHeader] =
            export.EligibleCount.ToString(CultureInfo.InvariantCulture);
        httpContext.Response.Headers[BlockedCoolingOffCountHeader] =
            export.BlockedCoolingOffCount.ToString(CultureInfo.InvariantCulture);
        httpContext.Response.Headers[MissingBankCountHeader] =
            export.MissingBankAccountCount.ToString(CultureInfo.InvariantCulture);

        byte[] payload = Encoding.UTF8.GetBytes(export.CsvContent);
        return Results.File(payload, contentType: "text/csv; charset=utf-8", fileDownloadName: export.FileName);
    }
}
