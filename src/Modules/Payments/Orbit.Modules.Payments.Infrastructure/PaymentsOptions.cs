namespace Orbit.Modules.Payments.Infrastructure;

internal enum PaymobProviderMode
{
    Stub = 0,
    Sandbox = 1,
}

internal sealed class PaymentsOptions
{
    public const string SectionName = "Payments:Paymob";

    public PaymobProviderMode Mode { get; set; } = PaymobProviderMode.Stub;

    public string BaseUrl { get; set; } = "https://accept.paymob.com";

    public string SecretKey { get; set; } = string.Empty;

    public string PublicKey { get; set; } = string.Empty;

    public string WebhookHmacSecret { get; set; } = string.Empty;

    public string WebhookSignatureHeader { get; set; } = "X-Paymob-Signature";

    public string WebhookTimestampHeader { get; set; } = "X-Paymob-Timestamp";

    public TimeSpan WebhookMaxSkew { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// ADR-0017: Egypt rails default to capture-at-checkout into Escrow; opt into auth-then-capture
    /// for card acquirers verified to support multi-partial capture within SLA.
    /// </summary>
    public bool EnableCardAuthThenCapture { get; set; }

    public int CardIntegrationId { get; set; } = 1001;

    public int MeezaIntegrationId { get; set; } = 1002;

    public int MobileWalletIntegrationId { get; set; } = 1003;

    public int FawryIntegrationId { get; set; } = 1004;
}
