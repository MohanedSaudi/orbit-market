using FluentValidation;

using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.SuspendStore;

internal sealed class SuspendStoreCommandValidator : AbstractValidator<SuspendStoreCommand>
{
    public SuspendStoreCommandValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.IdRequired");

        RuleFor(x => x.AdminUserId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.AdminRequired");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(Store.MaxSuspensionReasonLength)
            .WithErrorCode(StoreErrors.SuspensionReasonRequired.Code);
    }
}
