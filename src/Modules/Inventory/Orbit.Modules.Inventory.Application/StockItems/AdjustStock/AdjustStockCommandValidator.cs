using FluentValidation;

using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Application.StockItems.AdjustStock;

internal sealed class AdjustStockCommandValidator : AbstractValidator<AdjustStockCommand>
{
    public AdjustStockCommandValidator()
    {
        RuleFor(x => x.StockItemId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Delta).NotEqual(0);
        RuleFor(x => x.Reason)
            .NotEmpty()
            .Must(static reason => Enum.TryParse<AdjustmentReason>(reason, ignoreCase: true, out _))
            .WithMessage("Reason must be a valid AdjustmentReason.");
        RuleFor(x => x.Reference)
            .MaximumLength(StockAdjustment.MaxReferenceLength)
            .When(x => x.Reference is not null);
    }
}
