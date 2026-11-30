using System.Net;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Orbit.Modules.Identity.Infrastructure.Keycloak;

/// <summary>
/// Outbound HTTP resilience handler for Keycloak Admin REST calls: applies per-attempt timeout
/// and exponential backoff retries on transient 5xx/408/429 responses and transport faults.
/// </summary>
internal sealed partial class KeycloakResilienceHandler(
    IOptions<KeycloakOptions> options,
    TimeProvider timeProvider,
    ILogger<KeycloakResilienceHandler> logger) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        KeycloakOptions cfg = options.Value;
        int maxRetries = Math.Clamp(cfg.AdminRetryCount, 0, 5);
        TimeSpan timeout = cfg.AdminRequestTimeout > TimeSpan.Zero ? cfg.AdminRequestTimeout : TimeSpan.FromSeconds(10);
        TimeSpan baseDelay = cfg.AdminRetryBaseDelay > TimeSpan.Zero ? cfg.AdminRetryBaseDelay : TimeSpan.FromMilliseconds(200);

        byte[]? bufferedContent = request.Content is not null
            ? await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false)
            : null;
        KeyValuePair<string, IEnumerable<string>>[] contentHeaders = request.Content is not null
            ? [.. request.Content.Headers]
            : [];

        HttpResponseMessage? lastResponse = null;

        for (int attempt = 0; attempt <= maxRetries; attempt++)
        {
            using HttpRequestMessage cloned = CloneRequest(request, bufferedContent, contentHeaders);
            using CancellationTokenSource attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(timeout);

            try
            {
                HttpResponseMessage response = await base.SendAsync(cloned, attemptCts.Token).ConfigureAwait(false);
                if (!IsTransientStatusCode(response.StatusCode) || attempt == maxRetries)
                {
                    return response;
                }

                lastResponse = response;
                TimeSpan delay = ComputeBackoff(baseDelay, attempt);
                LogTransientStatusRetry(logger, (int)response.StatusCode, attempt + 1, maxRetries, delay.TotalMilliseconds);
                response.Dispose();
                lastResponse = null;

                await Task.Delay(delay, timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (attempt < maxRetries && !cancellationToken.IsCancellationRequested)
            {
                TimeSpan delay = ComputeBackoff(baseDelay, attempt);
                LogTransientExceptionRetry(logger, attempt + 1, maxRetries, delay.TotalMilliseconds, ex);
                await Task.Delay(delay, timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && attempt < maxRetries)
            {
                TimeSpan delay = ComputeBackoff(baseDelay, attempt);
                LogTimeoutRetry(logger, attempt + 1, maxRetries, delay.TotalMilliseconds, ex);
                await Task.Delay(delay, timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }

        return lastResponse ?? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
    }

    private static bool IsTransientStatusCode(HttpStatusCode statusCode) =>
        (int)statusCode >= 500 ||
        statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;

    private static TimeSpan ComputeBackoff(TimeSpan baseDelay, int attempt)
    {
        double multiplier = Math.Pow(2, attempt);
        return TimeSpan.FromMilliseconds(baseDelay.TotalMilliseconds * multiplier);
    }

    private static HttpRequestMessage CloneRequest(
        HttpRequestMessage original,
        byte[]? bufferedContent,
        KeyValuePair<string, IEnumerable<string>>[] contentHeaders)
    {
        HttpRequestMessage clone = new(original.Method, original.RequestUri)
        {
            Version = original.Version,
            VersionPolicy = original.VersionPolicy
        };

        foreach (KeyValuePair<string, IEnumerable<string>> header in original.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (bufferedContent is not null)
        {
            ByteArrayContent content = new(bufferedContent);
            foreach (KeyValuePair<string, IEnumerable<string>> header in contentHeaders)
            {
                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            clone.Content = content;
        }

        return clone;
    }

    [LoggerMessage(
        EventId = 4210,
        Level = LogLevel.Warning,
        Message = "Keycloak Admin API returned transient HTTP {StatusCode}; retrying attempt {Attempt}/{MaxRetries} after {DelayMs}ms.")]
    private static partial void LogTransientStatusRetry(ILogger logger, int statusCode, int attempt, int maxRetries, double delayMs);

    [LoggerMessage(
        EventId = 4211,
        Level = LogLevel.Warning,
        Message = "Keycloak Admin API transport fault; retrying attempt {Attempt}/{MaxRetries} after {DelayMs}ms.")]
    private static partial void LogTransientExceptionRetry(ILogger logger, int attempt, int maxRetries, double delayMs, Exception exception);

    [LoggerMessage(
        EventId = 4212,
        Level = LogLevel.Warning,
        Message = "Keycloak Admin API request timed out; retrying attempt {Attempt}/{MaxRetries} after {DelayMs}ms.")]
    private static partial void LogTimeoutRetry(ILogger logger, int attempt, int maxRetries, double delayMs, Exception exception);
}
