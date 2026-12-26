using System.Diagnostics;
using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Security;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Presentation.Commission;
using Orbit.Modules.Payments.Presentation.Disputes;
using Orbit.Modules.Payments.Presentation.Ledger;
using Orbit.Modules.Payments.Presentation.Payouts;
using Orbit.Modules.Payments.Presentation.Reconciliation;
using Orbit.Modules.Payments.Presentation.Webhooks;
using Orbit.Modules.Vendors.Contracts;

namespace Orbit.Modules.Payments.Presentation;

public static class PaymentsPolicies
{
    public const string Authenticated = "Payments.Authenticated";
    public const string FinanceOfficer = "Payments.FinanceOfficer";
    public const string VendorBankDetailsStepUp = "Payments.VendorBankDetailsStepUp";
    public const string PayoutApprovalStepUp = "Payments.PayoutApprovalStepUp";
    public const string AdminOnly = "Admin";
    public const string SupportAgent = "Payments.SupportAgent";
    public const string SupportRefundApprover = "Payments.SupportRefundApprover";
    public const string DisputeOperator = "Payments.DisputeOperator";
}

internal static class PaymentsClaimsHelper
{
    public static bool TryGetUserId(ClaimsPrincipal user, out Guid userId)
    {
        string? raw = user.FindFirst("user_id")?.Value
            ?? user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return Guid.TryParse(raw, out userId) && userId != Guid.Empty;
    }

    public static IResult UnauthenticatedProblem(HttpContext httpContext) =>
        Results.Problem(ProblemDetailsMapper.ToProblemDetails(
            Error.Unauthorized("Payments.Unauthenticated", "Authenticated user identifier claim is missing or invalid."),
            traceId: Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier,
            instance: httpContext.Request.Path));
}

internal sealed record PaymentsVendorOwnerRequirement : IAuthorizationRequirement;

internal sealed class PaymentsVendorOwnerAuthorizationHandler
    : AuthorizationHandler<PaymentsVendorOwnerRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PaymentsVendorOwnerRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (context.Resource is not HttpContext httpContext)
        {
            return;
        }

        if (!PaymentsClaimsHelper.TryGetUserId(context.User, out Guid userId))
        {
            return;
        }

        string? rawStoreId = httpContext.GetRouteValue("storeId")?.ToString();
        if (!Guid.TryParse(rawStoreId, out Guid storeId) || storeId == Guid.Empty)
        {
            return;
        }

        IVendorsApi vendorsApi = httpContext.RequestServices.GetRequiredService<IVendorsApi>();
        bool isMember = await vendorsApi
            .IsStoreMemberAsync(storeId, userId, httpContext.RequestAborted)
            .ConfigureAwait(false);

        if (isMember)
        {
            context.Succeed(requirement);
        }
    }
}

public static class PaymentsAuthorizationExtensions
{
    public static IServiceCollection AddPaymentsAuthorization(
        this IServiceCollection services,
        IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        PayoutOptions payoutOptions = new();
        configuration?.GetSection(PayoutOptions.SectionName).Bind(payoutOptions);

        int minimumAcr = payoutOptions.StepUpMinimumAcr >= 1
            ? payoutOptions.StepUpMinimumAcr
            : StepUpMfaPolicies.DefaultMinimumAcr;
        int maxAgeSeconds = payoutOptions.StepUpMaxAgeSeconds > 0
            ? payoutOptions.StepUpMaxAgeSeconds
            : StepUpMfaPolicies.DefaultMaxAgeSeconds;

        services.AddSingleton<IAuthorizationHandler, PaymentsVendorOwnerAuthorizationHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(PaymentsPolicies.Authenticated, policy => policy.RequireAuthenticatedUser())
            .AddPolicy(PaymentsPolicies.FinanceOfficer, policy => policy.RequireRole("Finance", "Admin"))
            .AddPolicy(PaymentsPolicies.VendorBankDetailsStepUp, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireRole("VendorOwner")
                    .AddRequirements(new PaymentsVendorOwnerRequirement())
                    .RequireStepUpMfa(minimumAcr, maxAgeSeconds))
            .AddPolicy(PaymentsPolicies.PayoutApprovalStepUp, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireRole("Finance", "Admin")
                    .RequireStepUpMfa(minimumAcr, maxAgeSeconds))
            .AddPolicy(PaymentsPolicies.AdminOnly, policy => policy.RequireRole("Admin"))
            .AddPolicy(PaymentsPolicies.SupportAgent, policy => policy.RequireRole("Support", "SeniorSupport", "Admin"))
            .AddPolicy(PaymentsPolicies.SupportRefundApprover, policy => policy.RequireRole("SeniorSupport", "Finance", "Admin"))
            .AddPolicy(PaymentsPolicies.DisputeOperator, policy => policy.RequireRole("Support", "SeniorSupport", "Finance", "Admin"));

        return services;
    }
}

public static class PaymentsEndpoints
{
    public static RouteGroupBuilder MapPaymentsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Per AR-04, internal payment, job & direct ledger-mutation commands (AuthorizePayment, CapturePayment,
        // VoidAuthorization, PostJournalEntry, ReleaseEscrow, ChargeCommission, RunReconciliation,
        // BuildPayoutBatch, SendPayouts) are never exposed over HTTP.
        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/payments")
            .WithTags("Payments");

        group.MapProviderWebhookEndpoint();
        group.MapChangeBankDetailsEndpoint();
        group.MapExportVendorPayoutsEndpoint();
        group.MapGetPayoutBatchesEndpoints();
        group.MapReviewPayoutBatchEndpoint();
        group.MapApprovePayoutBatchEndpoint();
        group.MapGetTrialBalanceEndpoint();
        group.MapGetReconciliationReportEndpoint();
        group.MapDisputeEndpoints();
        group.MapSetCategoryCommissionRateEndpoint();

        return group;
    }
}
