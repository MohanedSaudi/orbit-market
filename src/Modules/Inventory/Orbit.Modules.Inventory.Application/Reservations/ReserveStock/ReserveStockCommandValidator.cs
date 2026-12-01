using FluentValidation;

namespace Orbit.Modules.Inventory.Application.Reservations.ReserveStock;

internal sealed class ReserveStockCommandValidator : AbstractValidator<ReserveStockCommand>
{
    public ReserveStockCommandValidator()
    {
        RuleFor(x => x.OrderGroupId).NotEmpty();
        RuleFor(x => x.BuyerId).NotEmpty();
        RuleFor(x => x.Lines)
            .NotEmpty()
            .Must(lines => lines is null || lines.Select(static l => l.SkuId).Distinct().Count() == lines.Count)
            .WithMessage("Reservation cannot contain duplicate SKUs.");

        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.SkuId).NotEmpty();
            line.RuleFor(l => l.Quantity).GreaterThan(0);
        });
    }
}
