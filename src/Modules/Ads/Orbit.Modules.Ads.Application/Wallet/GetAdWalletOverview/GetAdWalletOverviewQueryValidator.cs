using FluentValidation;

namespace Orbit.Modules.Ads.Application.Wallet.GetAdWalletOverview;

internal sealed class GetAdWalletOverviewQueryValidator : AbstractValidator<GetAdWalletOverviewQuery>
{
    public GetAdWalletOverviewQueryValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.EntryLimit).InclusiveBetween(1, 200);
    }
}
