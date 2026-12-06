using Microsoft.Extensions.Options;

namespace Orbit.Modules.Fulfillment.Infrastructure.Couriers;

internal sealed class LabelPrinter(IOptions<FulfillmentOptions> options)
{
    public string ResolveLabelUrl(string carrierCode, string trackingNumber, string? courierLabelUrl = null)
    {
        if (!string.IsNullOrWhiteSpace(courierLabelUrl)
            && Uri.TryCreate(courierLabelUrl.Trim(), UriKind.Absolute, out Uri? parsed)
            && string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return parsed.AbsoluteUri;
        }

        string baseUrl = options.Value.LabelBaseUrl.TrimEnd('/');
        string carrierSegment = Uri.EscapeDataString(carrierCode.Trim().ToLowerInvariant());
        string trackingSegment = Uri.EscapeDataString(trackingNumber.Trim());
        return $"{baseUrl}/{carrierSegment}/{trackingSegment}.pdf";
    }
}
