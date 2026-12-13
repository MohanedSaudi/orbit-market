using System.Globalization;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Ordering.Domain.Returns;

internal static class ReturnErrors
{
    public const string ReturnWindowClosedCode = "Return.ReturnWindowClosed";

    public static readonly Error InvalidBuyerId =
        Error.Validation("Return.InvalidBuyerId", "Buyer identifier must be a non-empty GUID.");

    public static readonly Error InvalidStoreId =
        Error.Validation("Return.InvalidStoreId", "Store identifier must be a non-empty GUID.");

    public static readonly Error InvalidActorId =
        Error.Validation("Return.InvalidActorId", "Actor identifier must be a non-empty GUID.");

    public static readonly Error InvalidMaxRefundableAmount =
        Error.Validation("Return.InvalidMaxRefundableAmount", "Maximum refundable amount must be greater than zero.");

    public static readonly Error DetailsTooLong =
        Error.Validation(
            "Return.DetailsTooLong",
            $"Return details must not exceed {ReturnRequest.MaxDetailsLength} characters.");

    public static readonly Error TooManyPhotos =
        Error.Validation(
            "Return.TooManyPhotos",
            $"At most {ReturnRequest.MaxPhotoCount} return photos are allowed.");

    public static readonly Error InvalidPhotoUrl =
        Error.Validation(
            "Return.InvalidPhotoUrl",
            "Each return photo URL must be a non-empty HTTP(S) or relative path not exceeding 500 characters.");

    public static readonly Error RejectionReasonRequired =
        Error.Validation("Return.RejectionReasonRequired", "A rejection reason is required.");

    public static readonly Error RejectionReasonTooLong =
        Error.Validation(
            "Return.RejectionReasonTooLong",
            $"Rejection reason must not exceed {ReturnRequest.MaxReasonLength} characters.");

    public static readonly Error ResolutionNoteTooLong =
        Error.Validation(
            "Return.ResolutionNoteTooLong",
            $"Resolution note must not exceed {ReturnRequest.MaxReasonLength} characters.");

    public static readonly Error InvalidRefundAmount =
        Error.Validation("Return.InvalidRefundAmount", "Refund amount must be greater than zero.");

    public static readonly Error RefundExceedsOrderTotal =
        Error.Validation(
            "Return.RefundExceedsOrderTotal",
            "Refund amount cannot exceed the sub-order's refundable total.");

    public static readonly Error CurrencyMismatch =
        Error.Validation("Return.CurrencyMismatch", "Refund currency must match the return request currency.");

    public static readonly Error AlreadyCompleted =
        Error.Conflict("Return.AlreadyCompleted", "Return request has already been completed.");

    public static readonly Error ActiveReturnAlreadyExists =
        Error.Conflict(
            "Return.ActiveReturnAlreadyExists",
            "An active or completed return request already exists for this sub-order.");

    public static Error InvalidTransition(ReturnStatus current, ReturnStatus target) =>
        Error.Conflict(
            "Return.InvalidTransition",
            $"Cannot transition return request from '{current}' to '{target}'.");

    public static Error ReturnWindowClosed(DateTimeOffset closedAt, int windowDays) =>
        Error.Conflict(
            ReturnWindowClosedCode,
            string.Create(
                CultureInfo.InvariantCulture,
                $"The {windowDays}-day return window for this sub-order closed on {closedAt.ToUniversalTime():O}."));
}
