namespace Orbit.Modules.Fulfillment.Infrastructure;

public sealed class FulfillmentOptions
{
    public const string SectionName = "Fulfillment";

    public string DefaultCarrierCode { get; set; } = "BOSTA";
}
