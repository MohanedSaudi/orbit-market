using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.Modules.Payments.Presentation.Webhooks;

namespace Orbit.Modules.Payments.Presentation;

public static class PaymentsPolicies
{
    public const string Authenticated = "Payments.Authenticated";
    public const string FinanceOfficer = "Payments.FinanceOfficer";
    public const string AdminOnly = "Admin";
}

public static class PaymentsAuthorizationExtensions
{
    public static IServiceCollection AddPaymentsAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorizationBuilder()
            .AddPolicy(PaymentsPolicies.Authenticated, policy => policy.RequireAuthenticatedUser())
            .AddPolicy(PaymentsPolicies.FinanceOfficer, policy => policy.RequireRole("Finance", "Admin"))
            .AddPolicy(PaymentsPolicies.AdminOnly, policy => policy.RequireRole("Admin"));

        return services;
    }
}

public static class PaymentsEndpoints
{
    public static RouteGroupBuilder MapPaymentsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Per AR-04, internal payment & direct ledger-mutation commands (AuthorizePayment, CapturePayment,
        // VoidAuthorization, PostJournalEntry, ReleaseEscrow, ChargeCommission) are never exposed over HTTP.
        RouteGroupBuilder group = endpoints
            .MapGroup("/api/v1/payments")
            .WithTags("Payments");

        group.MapProviderWebhookEndpoint();

        return group;
    }
}
