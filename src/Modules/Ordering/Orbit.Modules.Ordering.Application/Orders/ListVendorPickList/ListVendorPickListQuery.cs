using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Application.Orders.ListVendorPickList;

internal sealed record ListVendorPickListQuery(
    Guid StoreId,
    Guid ActorUserId,
    bool IsAdmin,
    int Limit = 50) : IQuery<ListVendorPickListResponse>;

internal sealed record VendorPickListLine(
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid OrderLineId,
    Guid SkuId,
    string SkuCode,
    int Quantity,
    DateTimeOffset PlacedAt,
    DateTimeOffset ConfirmedAt);

internal sealed record ListVendorPickListResponse(
    Guid StoreId,
    IReadOnlyList<VendorPickListLine> Lines);

internal sealed class ListVendorPickListQueryValidator : AbstractValidator<ListVendorPickListQuery>
{
    public ListVendorPickListQueryValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Limit).InclusiveBetween(1, 200);
    }
}

internal sealed class ListVendorPickListQueryHandler(
    IOrderReadRepository orderReadRepository,
    IVendorsStoreGateway vendorsGateway,
    ILogger<ListVendorPickListQueryHandler> logger)
    : IQueryHandler<ListVendorPickListQuery, ListVendorPickListResponse>
{
    public async Task<Result<ListVendorPickListResponse>> HandleAsync(
        ListVendorPickListQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = OrderTelemetry.ActivitySource.StartActivity("ordering.vendor.pick_list");
        activity?.SetTag("orbit.ordering.store_id", request.StoreId);

        if (!request.IsAdmin)
        {
            Result<bool> membership = await vendorsGateway
                .IsStoreMemberAsync(request.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return Result.Failure<ListVendorPickListResponse>(membership.Error);
            }

            if (!membership.Value)
            {
                OrderTelemetry.StoreMembershipDenied(logger, "ListVendorPickList", request.StoreId, request.ActorUserId);
                return Result.Failure<ListVendorPickListResponse>(OrderUseCaseErrors.UnauthorizedStoreAction);
            }
        }

        IReadOnlyList<VendorPickListLine> lines = await orderReadRepository
            .ListVendorPickListAsync(request.StoreId, request.Limit, cancellationToken)
            .ConfigureAwait(false);

        OrderTelemetry.OrderQueriesCounter.Add(1, new KeyValuePair<string, object?>("query", "vendor_pick_list"));
        return Result.Success(new ListVendorPickListResponse(request.StoreId, lines));
    }
}
