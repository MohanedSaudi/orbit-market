using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

using Orbit.Modules.Vendors.Application.Observability;
using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores;

internal static partial class StoreTelemetry
{
    public static readonly Counter<long> StoreActions =
        VendorsTelemetry.Meter.CreateCounter<long>(
            "orbit.vendors.stores",
            "{action}",
            "Store lifecycle, profile, and staff membership actions by outcome.");

    [LoggerMessage(
        EventId = 4210,
        Level = LogLevel.Information,
        Message = "Store '{StoreId}' profile updated by owner '{ActorUserId}'.")]
    public static partial void ProfileUpdated(ILogger logger, Guid storeId, Guid actorUserId);

    [LoggerMessage(
        EventId = 4211,
        Level = LogLevel.Information,
        Message = "Store '{StoreId}' invited staff member '{MemberId}' with role '{Role}' by owner '{ActorUserId}'.")]
    public static partial void StaffInvited(ILogger logger, Guid storeId, Guid memberId, StoreMemberRole role, Guid actorUserId);

    [LoggerMessage(
        EventId = 4212,
        Level = LogLevel.Information,
        Message = "Store '{StoreId}' invitation '{MemberId}' accepted by user '{UserId}'.")]
    public static partial void InvitationAccepted(ILogger logger, Guid storeId, Guid memberId, Guid userId);

    [LoggerMessage(
        EventId = 4213,
        Level = LogLevel.Information,
        Message = "Store '{StoreId}' removed member '{MemberId}' by owner '{ActorUserId}'.")]
    public static partial void StaffRemoved(ILogger logger, Guid storeId, Guid memberId, Guid actorUserId);

    [LoggerMessage(
        EventId = 4214,
        Level = LogLevel.Information,
        Message = "Store '{StoreId}' suspended by admin '{AdminUserId}'.")]
    public static partial void StoreSuspended(ILogger logger, Guid storeId, Guid adminUserId);

    [LoggerMessage(
        EventId = 4215,
        Level = LogLevel.Information,
        Message = "Store '{StoreId}' reinstated by admin '{AdminUserId}'.")]
    public static partial void StoreReinstated(ILogger logger, Guid storeId, Guid adminUserId);
}
