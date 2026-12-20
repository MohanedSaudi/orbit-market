using FluentValidation;

namespace Orbit.Modules.Ads.Application.Placements.CancelPlacement;

internal sealed class CancelPlacementCommandValidator : AbstractValidator<CancelPlacementCommand>
{
    public CancelPlacementCommandValidator()
    {
        RuleFor(x => x.BookingId).NotEmpty();
        RuleFor(x => x.StoreId)
            .NotEmpty()
            .When(x => !x.CancelledByPlatform)
            .WithMessage("StoreId is required for vendor-initiated cancellation.");
        RuleFor(x => x.Reason)
            .MaximumLength(256)
            .When(x => x.Reason is not null);
    }
}
