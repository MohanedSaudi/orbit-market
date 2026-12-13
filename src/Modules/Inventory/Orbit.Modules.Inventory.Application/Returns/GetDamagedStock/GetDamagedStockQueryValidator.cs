using FluentValidation;

namespace Orbit.Modules.Inventory.Application.Returns.GetDamagedStock;

internal sealed class GetDamagedStockQueryValidator : AbstractValidator<GetDamagedStockQuery>
{
    public GetDamagedStockQueryValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.ActorUserId).NotEmpty();
        RuleFor(x => x.Limit).InclusiveBetween(1, 200);
    }
}
