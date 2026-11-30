using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Vendors.Contracts.Dtos;

namespace Orbit.Modules.Vendors.Application.Applications.GetApplication;

internal sealed record GetApplicationQuery(
    Guid ApplicationId,
    Guid RequestingUserId,
    bool IsAdmin) : IQuery<VendorApplicationDto>;
