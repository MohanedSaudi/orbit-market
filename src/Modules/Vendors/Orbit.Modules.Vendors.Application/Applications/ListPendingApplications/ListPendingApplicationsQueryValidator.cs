using FluentValidation;

namespace Orbit.Modules.Vendors.Application.Applications.ListPendingApplications;

internal sealed class ListPendingApplicationsQueryValidator : AbstractValidator<ListPendingApplicationsQuery>
{
    public ListPendingApplicationsQueryValidator()
    {
        RuleFor(x => x.Limit)
            .InclusiveBetween(1, 100)
            .WithErrorCode("Vendors.Application.InvalidLimit");
    }
}
