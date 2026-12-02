using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Extensions.Logging;

namespace Orbit.Modules.Payments.Infrastructure.Providers;

internal static partial class PaymentsProviderTelemetry
{
    public const string SourceName = "Orbit.Payments";

    public static readonly ActivitySource ActivitySource = new(SourceName);

    public static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> ProviderCalls = Meter.CreateCounter<long>(
        "orbit.payments.provider.calls",
        unit: "{call}",
        description: "Payment provider ACL outbound calls by operation, mode, and outcome.");

    public static readonly Counter<long> WebhookVerifications = Meter.CreateCounter<long>(
        "orbit.payments.webhooks.verifications",
        unit: "{webhook}",
        description: "Payment provider webhook signature and freshness verification outcomes.");

    [LoggerMessage(
        EventId = 4501,
        Level = LogLevel.Warning,
        Message = "Security: rejected payment provider webhook. Provider={Provider} Reason={Reason}")]
    public static partial void WebhookRejected(ILogger logger, string provider, string reason);

    [LoggerMessage(
        EventId = 4502,
        Level = LogLevel.Warning,
        Message = "Payment provider call failed. Provider={Provider} Operation={Operation} Reason={Reason}")]
    public static partial void ProviderCallFailed(ILogger logger, string provider, string operation, string reason);
}
