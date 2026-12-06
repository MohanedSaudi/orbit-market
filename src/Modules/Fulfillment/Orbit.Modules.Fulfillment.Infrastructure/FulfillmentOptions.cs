namespace Orbit.Modules.Fulfillment.Infrastructure;

public enum CourierGatewayMode
{
    Stub = 0,
    Sandbox = 1,
}

public sealed class CourierProviderOptions
{
    public string BaseUrl { get; set; } = string.Empty;

    public string ApiKey { get; set; } = string.Empty;

    public string WebhookHmacSecret { get; set; } = string.Empty;

    public string WebhookSignatureHeader { get; set; } = string.Empty;

    public string WebhookTimestampHeader { get; set; } = string.Empty;
}

public sealed class FulfillmentOptions
{
    public const string SectionName = "Fulfillment";

    public string DefaultCarrierCode { get; set; } = "BOSTA";

    public CourierGatewayMode Mode { get; set; } = CourierGatewayMode.Stub;

    public bool AllowManualFallback { get; set; } = true;

    public string LabelBaseUrl { get; set; } = "https://labels.orbit.local/shipments";

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public TimeSpan WebhookMaxSkew { get; set; } = TimeSpan.FromMinutes(5);

    public CourierProviderOptions Bosta { get; set; } = new()
    {
        BaseUrl = "https://stg-app.bosta.co",
        WebhookSignatureHeader = "X-Bosta-Signature",
        WebhookTimestampHeader = "X-Bosta-Timestamp",
    };

    public CourierProviderOptions Aramex { get; set; } = new()
    {
        BaseUrl = "https://ws.sbx.aramex.net",
        WebhookSignatureHeader = "X-Aramex-Signature",
        WebhookTimestampHeader = "X-Aramex-Timestamp",
    };
}
