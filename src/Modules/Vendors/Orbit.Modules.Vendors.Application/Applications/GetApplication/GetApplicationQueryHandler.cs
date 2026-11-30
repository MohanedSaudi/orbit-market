using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Application.Applications.GetApplication;

internal sealed class GetApplicationQueryHandler(
    IVendorApplicationReadRepository readRepository)
    : IQueryHandler<GetApplicationQuery, VendorApplicationDto>
{
    public async Task<Result<VendorApplicationDto>> HandleAsync(
        GetApplicationQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        VendorApplicationDto? application = await readRepository
            .GetByIdAsync(request.ApplicationId, cancellationToken)
            .ConfigureAwait(false);
        if (application is null)
        {
            return ApplicationUseCaseErrors.ApplicationNotFound;
        }

        if (!request.IsAdmin && application.ApplicantUserId != request.RequestingUserId)
        {
            return ApplicationUseCaseErrors.AccessDenied;
        }

        return Result.Success(application);
    }
}
