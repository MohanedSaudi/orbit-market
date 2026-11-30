using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Application.Applications.ListPendingApplications;

internal sealed record ListPendingApplicationsQuery(
    int Limit = 50,
    DateTimeOffset? CursorCreatedAt = null,
    Guid? CursorId = null) : IQuery<IReadOnlyList<VendorApplicationDto>>;
