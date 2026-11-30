using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Application.Abstractions;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Application.Applications.ListPendingApplications;

internal sealed class ListPendingApplicationsQueryHandler(
    IVendorApplicationReadRepository readRepository)
    : IQueryHandler<ListPendingApplicationsQuery, IReadOnlyList<VendorApplicationDto>>
{
    public async Task<Result<IReadOnlyList<VendorApplicationDto>>> HandleAsync(
        ListPendingApplicationsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        IReadOnlyList<VendorApplicationDto> items = await readRepository
            .ListPendingAsync(request.Limit, request.CursorCreatedAt, request.CursorId, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(items);
    }
}
