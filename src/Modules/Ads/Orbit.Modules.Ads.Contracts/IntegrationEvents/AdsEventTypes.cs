namespace Orbit.Modules.Ads.Contracts.IntegrationEvents;

public static class AdsEventTypes
{
    public const string CampaignActivated = "ads.campaign-activated";
    public const string CampaignPaused = "ads.campaign-paused";
    public const string CampaignBudgetExhausted = "ads.campaign-budget-exhausted";
    public const string PlacementBooked = "ads.placement-booked";
    public const string PlacementExpired = "ads.placement-expired";
    public const string AdWalletToppedUp = "ads.ad-wallet-topped-up";
    public const string AdWalletLow = "ads.ad-wallet-low";
    public const string AdClickCharged = "ads.ad-click-charged";
    public const string InvalidClickDiscarded = "ads.invalid-click-discarded";
    public const string AdSpendSettled = "ads.ad-spend-settled";
}
