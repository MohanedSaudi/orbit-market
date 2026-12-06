using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Application.Abstractions;
using Orbit.Modules.Fulfillment.Domain.Shipments;

namespace Orbit.Modules.Fulfillment.Application.Shipments.ListVendorShipments;

internal sealed record ListVendorShipmentsQuery(
    Guid StoreId,
    Guid ActorUserId,
    bool IsAdmin,
    string? Status = null,
    int Limit = 50) : IQuery<ListVendorShipmentsResponse>;

internal sealed record VendorShipmentItem(
    Guid ShipmentId,
    Guid SubOrderId,
    Guid StoreId,
    string Direction,
    string Status,
    string CarrierCode,
    string TrackingNumber,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? FailedAt);

internal sealed record ListVendorShipmentsResponse(
    Guid StoreId,
    IReadOnlyList<VendorShipmentItem> Shipments);

internal sealed class ListVendorShipmentsQueryValidator : AbstractValidator<ListVendorShipmentsQuery>
{
    public ListVendorShipmentsQueryValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Limit).InclusiveBetween(1, 200);
        RuleFor(x => x.Status)
            .Must(static status => string.IsNullOrWhiteSpace(status)
                || Enum.TryParse<ShipmentStatus>(status.Trim(), ignoreCase: true, out _))
            .WithMessage("Status must be a valid shipment status.");
    }
}

internal sealed class ListVendorShipmentsQueryHandler(
    IShipmentReadRepository readRepository,
    IFulfillmentStoreAccessGateway storeAccessGateway,
    ILogger<ListVendorShipmentsQueryHandler> logger)
    : IQueryHandler<ListVendorShipmentsQuery, ListVendorShipmentsResponse>
{
    private static readonly Error UnauthorizedStoreAction =
        Error.Forbidden("Fulfillment.UnauthorizedStoreAction", "You do not have permission to view shipments for this store.");

    public async Task<Result<ListVendorShipmentsResponse>> HandleAsync(
        ListVendorShipmentsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = FulfillmentApplicationTelemetry.ActivitySource.StartActivity("fulfillment.vendor.list_shipments");
        activity?.SetTag("orbit.fulfillment.store_id", request.StoreId);

        if (!request.IsAdmin)
        {
            Result<bool> membership = await storeAccessGateway
                .IsStoreMemberAsync(request.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return Result.Failure<ListVendorShipmentsResponse>(membership.Error);
            }

            if (!membership.Value)
            {
                FulfillmentApplicationTelemetry.StoreAccessDenied(logger, "ListVendorShipments", request.StoreId, request.ActorUserId);
                return Result.Failure<ListVendorShipmentsResponse>(UnauthorizedStoreAction);
            }
        }

        string? normalizedStatus = string.IsNullOrWhiteSpace(request.Status)
            ? null
            : Enum.Parse<ShipmentStatus>(request.Status.Trim(), ignoreCase: true).ToString();

        IReadOnlyList<VendorShipmentSummary> rows = await readRepository
            .ListVendorShipmentsAsync(request.StoreId, normalizedStatus, request.Limit, cancellationToken)
            .ConfigureAwait(false);

        FulfillmentApplicationTelemetry.Operations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "list_vendor_shipments"),
            new KeyValuePair<string, object?>("outcome", "succeeded"));

        return Result.Success(new ListVendorShipmentsResponse(
            request.StoreId,
            [.. rows.Select(static s => new VendorShipmentItem(
                s.ShipmentId,
                s.SubOrderId,
                s.StoreId,
                s.Direction,
                s.Status,
                s.CarrierCode,
                s.TrackingNumber,
                s.CreatedAt,
                s.UpdatedAt,
                s.DeliveredAt,
                s.FailedAt))]));
    }
}
