using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Application.Abstractions;

internal interface IVendorApplicationReadRepository
{
    Task<VendorApplicationDto?> GetByIdAsync(Guid applicationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<VendorApplicationDto>> ListPendingAsync(
        int limit,
        DateTimeOffset? cursorCreatedAt,
        Guid? cursorId,
        CancellationToken cancellationToken);
}
