using FluentValidation;

namespace Orbit.Modules.Catalog.Application.StoreCopies.GetStoreSummary;

internal sealed class GetStoreSummaryQueryValidator : AbstractValidator<GetStoreSummaryQuery>
{
    public GetStoreSummaryQueryValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty();
    }
}
