using FluentValidation;

using Orbit.Modules.Ads.Domain.Placements;

namespace Orbit.Modules.Ads.Application.Placements.BookPlacement;

internal sealed class BookPlacementCommandValidator : AbstractValidator<BookPlacementCommand>
{
    public BookPlacementCommandValidator()
    {
        RuleFor(x => x.SlotId).NotEmpty();
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.EndsAt)
            .GreaterThan(x => x.StartsAt)
            .WithMessage("EndsAt must be strictly after StartsAt.");
        RuleFor(x => x.CreativeUrl)
            .MaximumLength(PlacementBooking.MaxCreativeUrlLength)
            .When(x => x.CreativeUrl is not null);
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(256);
    }
}
