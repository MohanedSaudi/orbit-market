using Orbit.BuildingBlocks.Application.Messaging;

namespace Orbit.Modules.Vendors.Application.Applications.RejectApplication;

internal sealed record RejectApplicationCommand(
    Guid ApplicationId,
    Guid ReviewerUserId,
    string Reason) : ICommand;
