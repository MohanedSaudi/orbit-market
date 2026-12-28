using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ordering.Domain.Returns;

namespace Orbit.Modules.Ordering.Application.Returns;

internal sealed record ReturnRequestResponse(
    Guid ReturnRequestId,
    Guid SubOrderId,
    Guid OrderGroupId,
    Guid BuyerId,
    Guid StoreId,
    string Status,
    string Reason,
    string? Details,
    IReadOnlyList<string> PhotoUrls,
    long MaxRefundableMinorUnits,
    long? RefundMinorUnits,
    string CurrencyCode,
    DateTimeOffset RequestedAt,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? RejectedAt,
    string? RejectionReason,
    DateTimeOffset? CompletedAt,
    string? ResolutionNote);

internal sealed record ListVendorReturnsResponse(
    Guid StoreId,
    IReadOnlyList<ReturnRequestResponse> Returns);

internal interface IReturnReadRepository
{
    Task<ReturnRequestResponse?> GetByIdAsync(Guid returnRequestId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReturnRequestResponse>> ListVendorReturnsAsync(
        Guid storeId,
        string? statusFilter,
        int limit,
        CancellationToken cancellationToken);
}

internal static class ReturnRequestResponseMapper
{
    public static ReturnRequestResponse From(ReturnRequest returnRequest) =>
        new(
            returnRequest.Id.Value,
            returnRequest.SubOrderId.Value,
            returnRequest.OrderGroupId.Value,
            returnRequest.BuyerId,
            returnRequest.StoreId,
            returnRequest.Status.ToString(),
            returnRequest.Reason.ToString(),
            returnRequest.Details,
            returnRequest.PhotoUrls,
            returnRequest.MaxRefundableAmount.MinorUnits,
            returnRequest.RefundAmount?.MinorUnits,
            returnRequest.Currency.Code,
            returnRequest.RequestedAt,
            returnRequest.ApprovedAt,
            returnRequest.RejectedAt,
            returnRequest.RejectionReason,
            returnRequest.CompletedAt,
            returnRequest.ResolutionNote);
}

internal static partial class ReturnUseCaseErrors
{
    public const string ReturnWindowClosedErrorCode = ReturnErrors.ReturnWindowClosedCode;

    public static readonly Error ReturnNotFound =
        Error.NotFound("Ordering.ReturnNotFound", "The specified return request was not found.");

    public static readonly Error ReturnRequestDenied =
        Error.Forbidden("Ordering.ReturnRequestDenied", "Caller is not authorized to request a return for this sub-order.");

    public static readonly Error ReturnAccessDenied =
        Error.Forbidden("Ordering.ReturnAccessDenied", "Caller is not authorized to view this return request.");

    public static readonly Error ReturnActionDenied =
        Error.Forbidden("Ordering.ReturnActionDenied", "Caller is not an active member of the return request's store.");

    public static readonly Error ReturnNotReceived =
        Error.Conflict("Ordering.ReturnNotReceived", "Return cannot be completed before the return shipment has been received.");

    public static readonly Error InvalidStatusFilter =
        Error.Validation(
            "Ordering.InvalidReturnStatusFilter",
            "Status filter must be one of: Requested, Approved, Rejected, Completed.");

    public static bool TryExtractWindowDeadline(
        string description,
        out int windowDays,
        out DateTimeOffset closedAt)
    {
        windowDays = 0;
        closedAt = default;
        if (string.IsNullOrWhiteSpace(description))
        {
            return false;
        }

        Match match = WindowDeadlineRegex().Match(description);
        if (!match.Success)
        {
            return false;
        }

        return int.TryParse(match.Groups["days"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out windowDays)
            && DateTimeOffset.TryParse(
                match.Groups["deadline"].Value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out closedAt);
    }

    [GeneratedRegex(@"The (?<days>\d+)-day return window for this sub-order closed on (?<deadline>\S+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex WindowDeadlineRegex();
}

internal static partial class ReturnTelemetry
{
    public const string SourceName = "Orbit.Ordering.Returns";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    private static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> ReturnTransitionsCounter = Meter.CreateCounter<long>(
        "orbit.ordering.returns.transitions",
        unit: "{transition}",
        description: "Number of return request lifecycle transitions.");

    public static readonly Counter<long> ReturnQueriesCounter = Meter.CreateCounter<long>(
        "orbit.ordering.returns.queries",
        unit: "{query}",
        description: "Number of return read queries executed.");

    [LoggerMessage(EventId = 5301, Level = LogLevel.Information,
        Message = "ReturnRequest {ReturnRequestId} requested for SubOrder {SubOrderId} (Store {StoreId}) by actor {ActorUserId} with reason {Reason}.")]
    public static partial void ReturnRequested(
        ILogger logger,
        Guid returnRequestId,
        Guid subOrderId,
        Guid storeId,
        Guid actorUserId,
        ReturnReason reason);

    [LoggerMessage(EventId = 5302, Level = LogLevel.Information,
        Message = "ReturnRequest {ReturnRequestId} for SubOrder {SubOrderId} (Store {StoreId}) approved by actor {ActorUserId}.")]
    public static partial void ReturnApproved(
        ILogger logger,
        Guid returnRequestId,
        Guid subOrderId,
        Guid storeId,
        Guid actorUserId);

    [LoggerMessage(EventId = 5303, Level = LogLevel.Information,
        Message = "ReturnRequest {ReturnRequestId} for SubOrder {SubOrderId} (Store {StoreId}) rejected by actor {ActorUserId}; SubOrder reverted to Delivered.")]
    public static partial void ReturnRejected(
        ILogger logger,
        Guid returnRequestId,
        Guid subOrderId,
        Guid storeId,
        Guid actorUserId);

    [LoggerMessage(EventId = 5304, Level = LogLevel.Information,
        Message = "ReturnRequest {ReturnRequestId} for SubOrder {SubOrderId} (Store {StoreId}) completed by actor {ActorUserId} with refund {RefundMinorUnits} {CurrencyCode}.")]
    public static partial void ReturnCompleted(
        ILogger logger,
        Guid returnRequestId,
        Guid subOrderId,
        Guid storeId,
        Guid actorUserId,
        long refundMinorUnits,
        string currencyCode);

    [LoggerMessage(EventId = 5305, Level = LogLevel.Warning,
        Message = "Return action {Action} denied for ReturnRequest {ReturnRequestId} / SubOrder {SubOrderId} and actor {ActorUserId}.")]
    public static partial void ReturnActionDenied(
        ILogger logger,
        string action,
        Guid returnRequestId,
        Guid subOrderId,
        Guid actorUserId);
}
