using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Orbit.Modules.Notifications.Channels;

public sealed class SmsOptions
{
    public const string SectionName = "Notifications:Sms";

    public bool Enabled { get; init; }

    public string ProviderName { get; init; } = "EgyptSmsStub";

    public string SenderId { get; init; } = "OrbitMarket";

    public string DefaultCountryPrefix { get; init; } = "+20";
}

internal sealed record SmsMessage(
    string PhoneNumber,
    string Body,
    string Locale,
    Guid EventId);

internal enum SmsDeliveryOutcome
{
    Sent = 0,
    TransientFailure = 1,
    PermanentFailure = 2,
}

internal sealed record SmsSendResult(
    SmsDeliveryOutcome Outcome,
    string? NormalizedPhoneNumber = null,
    string? ProviderMessageId = null,
    string? ErrorMessage = null)
{
    public static SmsSendResult Sent(string normalizedPhone, string messageId) =>
        new(SmsDeliveryOutcome.Sent, normalizedPhone, messageId);

    public static SmsSendResult Transient(string error) =>
        new(SmsDeliveryOutcome.TransientFailure, ErrorMessage: error);

    public static SmsSendResult Permanent(string error) =>
        new(SmsDeliveryOutcome.PermanentFailure, ErrorMessage: error);
}

internal interface ISmsSender
{
    Task<SmsSendResult> SendAsync(SmsMessage message, CancellationToken cancellationToken);
}

internal static class EgyptPhoneNormalizer
{
    public static bool TryNormalize(string? rawPhone, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPhone))
        {
            return false;
        }

        string digits = new([.. rawPhone.Where(char.IsDigit)]);
        string national;

        if (digits.StartsWith("20", StringComparison.Ordinal) && digits.Length == 12)
        {
            national = digits[2..];
        }
        else if (digits.StartsWith("01", StringComparison.Ordinal) && digits.Length == 11)
        {
            national = digits[1..];
        }
        else if (digits.StartsWith('1') && digits.Length == 10)
        {
            national = digits;
        }
        else
        {
            return false;
        }

        if (national[0] != '1' || national[1] is not ('0' or '1' or '2' or '5'))
        {
            return false;
        }

        normalized = $"+20{national}";
        return true;
    }
}

/// <summary>
/// Egypt SMS adapter stub behind <see cref="ISmsSender"/> for R2 SMS/WhatsApp readiness.
/// Normalizes Egyptian mobile numbers (+2010/+2011/+2012/+2015) without making external HTTP calls.
/// </summary>
internal sealed class EgyptSmsSenderStub(
    IOptions<SmsOptions> options,
    ILogger<EgyptSmsSenderStub> logger) : ISmsSender
{
    public Task<SmsSendResult> SendAsync(SmsMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        SmsOptions cfg = options.Value;
        using Activity? activity = NotificationsTelemetry.ActivitySource.StartActivity("notifications.sms.send");
        activity?.SetTag("orbit.notifications.provider", cfg.ProviderName);
        activity?.SetTag("orbit.notifications.locale", message.Locale);
        activity?.SetTag("orbit.notifications.event_id", message.EventId);

        if (string.IsNullOrWhiteSpace(message.Body))
        {
            return Task.FromResult(SmsSendResult.Permanent("SMS body is required."));
        }

        if (!EgyptPhoneNormalizer.TryNormalize(message.PhoneNumber, out string normalizedPhone))
        {
            activity?.SetStatus(ActivityStatusCode.Error, "InvalidEgyptPhoneNumber");
            return Task.FromResult(SmsSendResult.Permanent("Phone number must be a valid Egyptian mobile number (+2010/11/12/15)."));
        }

        string messageId = $"eg-stub-{Guid.NewGuid():N}";
        NotificationsTelemetry.SmsStubAccepted(
            logger,
            messageId,
            cfg.ProviderName,
            cfg.SenderId,
            message.EventId,
            cfg.Enabled,
            message.Locale);

        return Task.FromResult(SmsSendResult.Sent(normalizedPhone, messageId));
    }
}
