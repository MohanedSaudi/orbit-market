using FluentValidation;

using Orbit.Modules.Catalog.Domain.StoreCopies;

namespace Orbit.Modules.Catalog.Application.StoreCopies.RefreshStoreSummary;

internal sealed class RefreshStoreSummaryCommandValidator : AbstractValidator<RefreshStoreSummaryCommand>
{
    public RefreshStoreSummaryCommandValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty();

        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(StoreSummary.MaxNameLength);

        RuleFor(x => x.NameAr)
            .MaximumLength(StoreSummary.MaxNameLength)
            .When(x => !string.IsNullOrWhiteSpace(x.NameAr));

        RuleFor(x => x.SourceAggregateVersion)
            .GreaterThanOrEqualTo(0);
    }
}
