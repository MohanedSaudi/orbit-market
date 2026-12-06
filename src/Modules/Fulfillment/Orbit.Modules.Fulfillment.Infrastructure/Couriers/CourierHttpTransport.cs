using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Fulfillment.Infrastructure.Couriers;

internal static class CourierHttpTransport
{
    public const string IdempotencyKeyHeaderName = "Idempotency-Key";
    public const int MaxIdempotencyKeyLength = 128;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static Result<string> ValidateIdempotencyKey(string? idempotencyKey)
    {
        string normalized = idempotencyKey?.Trim() ?? string.Empty;
        return normalized.Length == 0 || normalized.Length > MaxIdempotencyKeyLength
            ? Error.Validation("Fulfillment.InvalidIdempotencyKey", "A non-empty idempotency key (<= 128 chars) is required.")
            : Result.Success(normalized);
    }

    public static async Task<Result<string?>> PostJsonAsync(
        HttpClient httpClient,
        string carrierCode,
        CourierGatewayMode mode,
        CourierProviderOptions provider,
        string relativePath,
        object payload,
        string idempotencyKey,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        if (mode == CourierGatewayMode.Stub)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Result.Success<string?>(null);
        }

        if (!Uri.TryCreate(provider.BaseUrl, UriKind.Absolute, out Uri? baseUri))
        {
            return Fail(logger, carrierCode, mode, "invalid_base_url", $"Courier '{carrierCode}' base URL is not configured.");
        }

        if (string.IsNullOrWhiteSpace(provider.ApiKey))
        {
            return Fail(logger, carrierCode, mode, "missing_api_key", $"Courier '{carrierCode}' credentials are not configured.");
        }

        using HttpRequestMessage message = new(HttpMethod.Post, new Uri(baseUri, relativePath));
        message.Headers.TryAddWithoutValidation("Authorization", provider.ApiKey);
        message.Headers.TryAddWithoutValidation(IdempotencyKeyHeaderName, idempotencyKey);
        message.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");

        try
        {
            using HttpResponseMessage response = await httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Fail(
                    logger,
                    carrierCode,
                    mode,
                    $"http_{(int)response.StatusCode}",
                    $"Courier '{carrierCode}' rejected booking with HTTP {(int)response.StatusCode}.");
            }

            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success<string?>(body);
        }
        catch (HttpRequestException)
        {
            return Fail(logger, carrierCode, mode, "network_error", $"Courier '{carrierCode}' could not be reached.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Fail(logger, carrierCode, mode, "timeout", $"Courier '{carrierCode}' booking timed out.");
        }
    }

    public static Error Fail(ILogger logger, string carrierCode, CourierGatewayMode mode, string reason, string description)
    {
        FulfillmentCourierTelemetry.CourierCallFailed(logger, carrierCode, mode.ToString(), reason);
        return Error.Failure("Fulfillment.CourierBookingFailed", description);
    }
}
