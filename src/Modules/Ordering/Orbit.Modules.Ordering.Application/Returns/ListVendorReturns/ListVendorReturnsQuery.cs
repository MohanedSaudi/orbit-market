using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Application.Orders;
using Orbit.Modules.Ordering.Domain.Returns;

namespace Orbit.Modules.Ordering.Application.Returns.ListVendorReturns;

internal sealed record ListVendorReturnsQuery(
    Guid StoreId,
    Guid ActorUserId,
    bool IsAdmin,
    string? StatusFilter,
    int Limit = 50) : IQuery<ListVendorReturnsResponse>;

internal sealed class ListVendorReturnsQueryValidator : AbstractValidator<ListVendorReturnsQuery>
{
    public const int MaxLimit = 200;

    public ListVendorReturnsQueryValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Limit).InclusiveBetween(1, MaxLimit);
        RuleFor(x => x.StatusFilter)
            .Must(static s => string.IsNullOrWhiteSpace(s) || Enum.TryParse<ReturnStatus>(s.Trim(), ignoreCase: true, out _))
            .WithMessage("Status filter must be one of: Requested, Approved, Rejected, Completed.");
    }
}

internal sealed class ListVendorReturnsQueryHandler(
    IReturnReadRepository returnReadRepository,
    IVendorsStoreGateway vendorsGateway,
    ILogger<ListVendorReturnsQueryHandler> logger)
    : IQueryHandler<ListVendorReturnsQuery, ListVendorReturnsResponse>
{
    public async Task<Result<ListVendorReturnsResponse>> HandleAsync(
        ListVendorReturnsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = ReturnTelemetry.ActivitySource.StartActivity("ordering.returns.list_vendor");
        activity?.SetTag("orbit.ordering.store_id", request.StoreId);

        if (!request.IsAdmin)
        {
            Result<bool> membership = await vendorsGateway
                .IsStoreMemberAsync(request.StoreId, request.ActorUserId, cancellationToken)
                .ConfigureAwait(false);
            if (membership.IsFailure)
            {
                return Result.Failure<ListVendorReturnsResponse>(membership.Error);
            }

            if (!membership.Value)
            {
                ReturnTelemetry.ReturnActionDenied(logger, "list_vendor", Guid.Empty, Guid.Empty, request.ActorUserId);
                return Result.Failure<ListVendorReturnsResponse>(ReturnUseCaseErrors.ReturnActionDenied);
            }
        }

        string? normalizedStatus = null;
        if (!string.IsNullOrWhiteSpace(request.StatusFilter))
        {
            if (!Enum.TryParse<ReturnStatus>(request.StatusFilter.Trim(), ignoreCase: true, out ReturnStatus parsed))
            {
                return Result.Failure<ListVendorReturnsResponse>(ReturnUseCaseErrors.InvalidStatusFilter);
            }

            normalizedStatus = parsed.ToString();
        }

        IReadOnlyList<ReturnRequestResponse> items = await returnReadRepository
            .ListVendorReturnsAsync(request.StoreId, normalizedStatus, request.Limit, cancellationToken)
            .ConfigureAwait(false);

        ReturnTelemetry.ReturnQueriesCounter.Add(1, new KeyValuePair<string, object?>("query", "list_vendor_returns"));
        return Result.Success(new ListVendorReturnsResponse(request.StoreId, items));
    }
}
