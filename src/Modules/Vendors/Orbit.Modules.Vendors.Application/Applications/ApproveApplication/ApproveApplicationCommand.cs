using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Vendors.Application.Applications.ApproveApplication;

internal sealed record ApproveApplicationCommand(
    Guid ApplicationId,
    Guid ReviewerUserId) : ICommand<Guid>;
