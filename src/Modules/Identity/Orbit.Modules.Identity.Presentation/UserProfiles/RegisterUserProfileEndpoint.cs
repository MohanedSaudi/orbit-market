using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.UserProfiles.RegisterUserProfile;

namespace Orbit.Modules.Identity.Presentation.UserProfiles;

internal static class RegisterUserProfileEndpoint
{
    public static RouteHandlerBuilder MapRegisterUserProfile(this RouteGroupBuilder group) =>
        group.MapPost("/profiles/register", HandleAsync)
            .AllowAnonymous()
            .RequireRateLimiting(IdentityPolicies.RegistrationRateLimit)
            .WithName("RegisterUserProfile")
            .Produces<RegisterUserProfileResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

    private static async Task<IResult> HandleAsync(
        RegisterUserProfileRequest request,
        IDispatcher dispatcher,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        RegisterUserProfileCommand command = new(
            Email: request.Email,
            Password: request.Password,
            DisplayName: request.DisplayName,
            PhoneNumber: request.PhoneNumber,
            KeycloakSubjectId: null,
            IsFromWebhook: false);

        Result<RegisterUserProfileResponse> result = await dispatcher
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);

        return result.Match(
            onSuccess: response => Results.Accepted(uri: null, value: response),
            onFailure: error => Results.Problem(ProblemDetailsMapper.ToProblemDetails(
                error,
                traceId: httpContext.TraceIdentifier,
                instance: httpContext.Request.Path)));
    }
}
