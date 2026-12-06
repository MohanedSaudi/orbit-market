using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Orbit.Modules.Notifications.Channels;

public enum EmailProviderKind
{
    Smtp = 0,
    Ses = 1,
}

public sealed class EmailOptions
{
    public const string SectionName = "Notifications:Email";

    public EmailProviderKind Provider { get; init; } = EmailProviderKind.Smtp;

    public string FromAddress { get; init; } = "no-reply@orbit.local";

    public string FromName { get; init; } = "Orbit Market";

    public string SmtpHost { get; init; } = "localhost";

    public int SmtpPort { get; init; } = 1025;

    public bool SmtpUseSsl { get; init; }

    public string? SmtpUsername { get; init; }

    public string? SmtpPassword { get; init; }

    public string SesEndpoint { get; init; } = "https://email.me-central-1.amazonaws.com";

    public string SesRegion { get; init; } = "me-central-1";

    public string? SesAccessToken { get; init; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(FromAddress))
        {
            throw new ArgumentException("FromAddress is required.", nameof(FromAddress));
        }

        if (Provider == EmailProviderKind.Smtp && (string.IsNullOrWhiteSpace(SmtpHost) || SmtpPort is < 1 or > 65535))
        {
            throw new ArgumentException("Valid SmtpHost and SmtpPort are required for SMTP.", nameof(SmtpHost));
        }

        if (Provider == EmailProviderKind.Ses && !Uri.TryCreate(SesEndpoint, UriKind.Absolute, out _))
        {
            throw new ArgumentException("Valid absolute SesEndpoint is required for SES.", nameof(SesEndpoint));
        }

        if (Timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(Timeout), "Timeout must be positive.");
        }
    }
}

internal sealed record EmailMessage(string ToAddress, string Subject, string HtmlBody, string Locale, Guid EventId);

internal enum EmailDeliveryOutcome
{
    Sent = 0,
    TransientFailure = 1,
    PermanentFailure = 2,
}

internal sealed record EmailSendResult(EmailDeliveryOutcome Outcome, string? ErrorMessage = null)
{
    public static EmailSendResult Sent() => new(EmailDeliveryOutcome.Sent);

    public static EmailSendResult Transient(string error) => new(EmailDeliveryOutcome.TransientFailure, error);

    public static EmailSendResult Permanent(string error) => new(EmailDeliveryOutcome.PermanentFailure, error);
}

internal interface IEmailSender
{
    Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

internal interface ISmtpTransport
{
    Task SendAsync(MailMessage message, EmailOptions options, CancellationToken cancellationToken);
}

internal sealed class SmtpClientTransport : ISmtpTransport
{
    public async Task SendAsync(MailMessage message, EmailOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);

        using SmtpClient client = new(options.SmtpHost, options.SmtpPort)
        {
            EnableSsl = options.SmtpUseSsl,
            Timeout = (int)Math.Clamp(options.Timeout.TotalMilliseconds, 1000, int.MaxValue),
        };

        if (!string.IsNullOrWhiteSpace(options.SmtpUsername))
        {
            client.Credentials = new NetworkCredential(options.SmtpUsername, options.SmtpPassword);
        }

        await client.SendMailAsync(message, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class SmtpEmailSender(ISmtpTransport transport, IOptions<EmailOptions> options) : IEmailSender
{
    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        EmailOptions cfg = options.Value;
        cfg.Validate();

        using MailMessage mail = new()
        {
            From = new MailAddress(cfg.FromAddress, cfg.FromName),
            Subject = message.Subject,
            Body = message.HtmlBody,
            IsBodyHtml = true,
        };
        mail.To.Add(message.ToAddress);

        try
        {
            await transport.SendAsync(mail, cfg, cancellationToken).ConfigureAwait(false);
            return EmailSendResult.Sent();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SmtpException ex)
        {
            return IsTransientSmtpStatus(ex.StatusCode)
                ? EmailSendResult.Transient($"SMTP {(int)ex.StatusCode}: {ex.Message}")
                : EmailSendResult.Permanent($"SMTP {(int)ex.StatusCode}: {ex.Message}");
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException)
        {
            return EmailSendResult.Transient($"SMTP transport error: {ex.Message}");
        }
        catch (FormatException ex)
        {
            return EmailSendResult.Permanent($"Invalid email address: {ex.Message}");
        }
    }

    private static bool IsTransientSmtpStatus(SmtpStatusCode statusCode) =>
        statusCode is SmtpStatusCode.ServiceNotAvailable
            or SmtpStatusCode.MailboxBusy
            or SmtpStatusCode.LocalErrorInProcessing
            or SmtpStatusCode.InsufficientStorage
            or SmtpStatusCode.ClientNotPermitted
            or SmtpStatusCode.GeneralFailure
            || ((int)statusCode >= 400 && (int)statusCode < 500);
}

internal sealed class SesEmailSender(HttpClient httpClient, IOptions<EmailOptions> options) : IEmailSender
{
    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        EmailOptions cfg = options.Value;
        cfg.Validate();

        Uri endpoint = new(new Uri(cfg.SesEndpoint.TrimEnd('/') + "/"), "v2/email/outbound-emails");
        using HttpRequestMessage request = new(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new
            {
                FromEmailAddress = cfg.FromAddress,
                Destination = new { ToAddresses = new[] { message.ToAddress } },
                Content = new
                {
                    Simple = new
                    {
                        Subject = new { Data = message.Subject, Charset = "UTF-8" },
                        Body = new { Html = new { Data = message.HtmlBody, Charset = "UTF-8" } },
                    },
                },
            }),
        };

        if (!string.IsNullOrWhiteSpace(cfg.SesAccessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.SesAccessToken);
        }

        try
        {
            using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return EmailSendResult.Sent();
            }

            int status = (int)response.StatusCode;
            return status == (int)HttpStatusCode.TooManyRequests || status >= 500
                ? EmailSendResult.Transient($"SES HTTP {status}")
                : EmailSendResult.Permanent($"SES HTTP {status}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException)
        {
            return EmailSendResult.Transient($"SES transport error: {ex.Message}");
        }
    }
}

internal sealed class EmailSender(
    SmtpEmailSender smtpSender,
    SesEmailSender sesSender,
    IOptions<EmailOptions> options,
    ILogger<EmailSender> logger) : IEmailSender
{
    public async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        EmailProviderKind provider = options.Value.Provider;
        string providerName = provider.ToString();
        using Activity? activity = NotificationsTelemetry.ActivitySource.StartActivity("notifications.email.send");
        activity?.SetTag("orbit.notifications.provider", providerName);
        activity?.SetTag("orbit.notifications.locale", message.Locale);
        activity?.SetTag("orbit.notifications.event_id", message.EventId);

        IEmailSender activeSender = provider == EmailProviderKind.Ses ? sesSender : smtpSender;
        EmailSendResult result = await activeSender.SendAsync(message, cancellationToken).ConfigureAwait(false);

        string masked = NotificationsTelemetry.MaskEmail(message.ToAddress);
        if (result.Outcome == EmailDeliveryOutcome.Sent)
        {
            NotificationsTelemetry.EmailsSent.Add(1, new KeyValuePair<string, object?>("provider", providerName));
            NotificationsTelemetry.EmailSent(logger, providerName, masked, message.EventId, message.Locale);
        }
        else
        {
            activity?.SetStatus(ActivityStatusCode.Error, result.Outcome.ToString());
            NotificationsTelemetry.EmailsFailed.Add(
                1,
                new KeyValuePair<string, object?>("provider", providerName),
                new KeyValuePair<string, object?>("outcome", result.Outcome.ToString()));
            NotificationsTelemetry.EmailDeliveryFailed(
                logger,
                result.Outcome.ToString(),
                providerName,
                masked,
                message.EventId,
                result.ErrorMessage ?? "Unknown");
        }

        return result;
    }
}
