using FluentValidation;

using Orbit.Modules.Inventory.Domain.Returns;

namespace Orbit.Modules.Inventory.Application.Returns.InspectReturnedItem;

internal sealed class InspectReturnedItemCommandValidator : AbstractValidator<InspectReturnedItemCommand>
{
    public InspectReturnedItemCommandValidator()
    {
        RuleFor(x => x.SubOrderId).NotEmpty();
        RuleFor(x => x.StockItemId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Quantity).GreaterThan(0);
        RuleFor(x => x.Condition).NotEmpty();
        RuleFor(x => x.Notes)
            .MaximumLength(InspectionResult.MaxNotesLength)
            .When(static x => x.Notes is not null);
    }
}
