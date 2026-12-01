using FluentValidation;

using Orbit.Modules.Vendors.Domain.Stores;

namespace Orbit.Modules.Vendors.Application.Stores.UpdateStoreProfile;

internal sealed class UpdateStoreProfileCommandValidator : AbstractValidator<UpdateStoreProfileCommand>
{
    public UpdateStoreProfileCommandValidator()
    {
        RuleFor(x => x.StoreId)
            .NotEmpty()
            .WithErrorCode("Vendors.Store.IdRequired");

        RuleFor(x => x.ActorUserId)
            .NotEmpty()
            .WithErrorCode(StoreErrors.UnauthorizedStoreAction.Code);

        RuleFor(x => x.Name)
            .NotEmpty()
            .WithErrorCode(StoreErrors.NameRequired.Code)
            .MaximumLength(Store.MaxNameLength)
            .WithErrorCode(StoreErrors.NameTooLong.Code);

        RuleFor(x => x.NameAr)
            .MaximumLength(Store.MaxNameLength)
            .When(x => !string.IsNullOrWhiteSpace(x.NameAr))
            .WithErrorCode(StoreErrors.NameTooLong.Code);

        RuleFor(x => x.ReturnPolicy)
            .MaximumLength(StoreSettings.MaxPolicyLength)
            .When(x => !string.IsNullOrWhiteSpace(x.ReturnPolicy))
            .WithErrorCode(StoreErrors.PolicyTooLong.Code);

        RuleFor(x => x.ShippingPolicy)
            .MaximumLength(StoreSettings.MaxPolicyLength)
            .When(x => !string.IsNullOrWhiteSpace(x.ShippingPolicy))
            .WithErrorCode(StoreErrors.PolicyTooLong.Code);

        RuleFor(x => x.SupportEmail)
            .MaximumLength(StoreSettings.MaxSupportEmailLength)
            .When(x => !string.IsNullOrWhiteSpace(x.SupportEmail))
            .WithErrorCode(StoreErrors.SupportContactTooLong.Code);

        RuleFor(x => x.SupportPhone)
            .MaximumLength(StoreSettings.MaxSupportPhoneLength)
            .When(x => !string.IsNullOrWhiteSpace(x.SupportPhone))
            .WithErrorCode(StoreErrors.SupportContactTooLong.Code);
    }
}
