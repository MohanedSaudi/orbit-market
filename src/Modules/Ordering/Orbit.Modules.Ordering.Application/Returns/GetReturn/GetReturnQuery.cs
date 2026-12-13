using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Orders;

namespace Orbit.Modules.Ordering.Application.Returns.GetReturn;

internal sealed record GetReturnQuery(
    Guid ReturnRequestId,
    Guid ActorUserId,
    bool IsAdmin) : IQuery<ReturnRequestResponse>;

internal sealed class GetReturnQueryValidator : AbstractValidator<GetReturnQuery>
{
    public GetReturnQueryValidator()
    {
        RuleFor(x => x.ReturnRequestId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
    }
}

internal sealed class GetReturnQueryHandler(
    IReturnReadRepository returnReadRepository,
    IVendorsStoreGateway vendorsGateway,
    ILogger<GetReturnQueryHandler> logger)
    : IQueryHandler<GetReturnQuery, ReturnRequestResponse>
{
    public async Task<Result<ReturnRequestResponse>> HandleAsync(
        GetReturnQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReturnTelemetry.ActivitySource.StartActivity("ordering.returns.get");
        activity?.SetTag("orbit.ordering.return_request_id", request.ReturnRequestId);

        ReturnRequestResponse? record = await returnReadRepository
            .GetByIdAsync(request.ReturnRequestId, cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return Result.Failure<ReturnRequestResponse>(ReturnUseCaseErrors.ReturnNotFound);
        }

        if (record.BuyerId != request.ActorUserId && !request.IsAdmin)
        {
            Result<bool> membership = await vendorsGateway
                .IsStoreMemberAsync(record.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return Result.Failure<ReturnRequestResponse>(membership.Error);
            }

            if (!membership.Value)
            {
                ReturnTelemetry.ReturnActionDenied(
                    logger,
                    "get",
                    record.ReturnRequestId,
                    record.SubOrderId,
                    request.ActorUserId);
                return Result.Failure<ReturnRequestResponse>(ReturnUseCaseErrors.ReturnAccessDenied);
            }
        }

        ReturnTelemetry.ReturnQueriesCounter.Add(1, new KeyValuePair<string, object?>("query", "get_return"));
        return Result.Success(record);
    }
}
