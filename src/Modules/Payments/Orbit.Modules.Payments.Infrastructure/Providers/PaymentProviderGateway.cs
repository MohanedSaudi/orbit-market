using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.PaymentIntents;

namespace Orbit.Modules.Payments.Infrastructure.Providers;

internal sealed class PaymentProviderGateway(
    HttpClient httpClient,
    IOptions<PaymentsOptions> options,
    ILogger<PaymentProviderGateway> logger) : IPaymentProviderGateway
{
    private const string IntentionPath = "/v1/intention/";
    private const string CapturePath = "/api/acceptance/capture";
    private const string VoidPath = "/api/acceptance/void_refund/void";
    private const string RefundPath = "/api/acceptance/void_refund/refund";

    public string ProviderName => ProviderModelMapper.PaymobProviderName;

    public CaptureMode ResolveCaptureMode(PaymentMethod paymentMethod) =>
        ProviderModelMapper.ResolveCaptureMode(paymentMethod, options.Value);

    public async Task<Result<ProviderInitiationResult>> InitiatePaymentAsync(
        ProviderInitiatePaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Result<string> keyCheck = ValidateIdempotencyKey(request.IdempotencyKey);
        if (keyCheck.IsFailure)
        {
            return keyCheck.Error;
        }

        PaymentsOptions cfg = options.Value;
        CaptureMode captureMode = ProviderModelMapper.ResolveCaptureMode(request.PaymentMethod, cfg);
        object payload = ProviderModelMapper.BuildIntentionPayload(request, captureMode, cfg, keyCheck.Value);

        Result<string?> responseJson = await SendAsync("initiate", IntentionPath, payload, keyCheck.Value, cfg, cancellationToken)
            .ConfigureAwait(false);
        if (responseJson.IsFailure)
        {
            return responseJson.Error;
        }

        if (responseJson.Value is null)
        {
            string txId = $"paymob_stub_{request.PaymentIntentId.Value:N}";
            string clientToken = $"stub_cs_{request.PaymentIntentId.Value:N}";
            string redirectUrl = $"{cfg.BaseUrl.TrimEnd('/')}/unifiedcheckout/?clientSecret={clientToken}";
            return Result.Success(new ProviderInitiationResult(
                ProviderReference.Create(ProviderName, txId).Value,
                captureMode,
                clientToken,
                redirectUrl,
                keyCheck.Value));
        }

        return ProviderModelMapper.MapInitiationResponse(responseJson.Value, captureMode, keyCheck.Value);
    }

    public Task<Result<ProviderOperationResult>> CapturePaymentAsync(
        ProviderCapturePaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ExecuteTransactionActionAsync(
            "capture",
            CapturePath,
            request.ProviderReference,
            request.IdempotencyKey,
            key => ProviderModelMapper.BuildCapturePayload(request, key),
            cancellationToken);
    }

    public Task<Result<ProviderOperationResult>> VoidAuthorizationAsync(
        ProviderVoidPaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ExecuteTransactionActionAsync(
            "void",
            VoidPath,
            request.ProviderReference,
            request.IdempotencyKey,
            key => ProviderModelMapper.BuildVoidPayload(request, key),
            cancellationToken);
    }

    public Task<Result<ProviderOperationResult>> RefundPaymentAsync(
        ProviderRefundPaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ExecuteTransactionActionAsync(
            "refund",
            RefundPath,
            request.ProviderReference,
            request.IdempotencyKey,
            key => ProviderModelMapper.BuildRefundPayload(request, key),
            cancellationToken);
    }

    private async Task<Result<ProviderOperationResult>> ExecuteTransactionActionAsync(
        string operation,
        string relativePath,
        ProviderReference reference,
        string idempotencyKey,
        Func<string, object> payloadFactory,
        CancellationToken cancellationToken)
    {
        Result<string> keyCheck = ValidateIdempotencyKey(idempotencyKey);
        if (keyCheck.IsFailure)
        {
            return keyCheck.Error;
        }

        Result<string?> responseJson = await SendAsync(
                operation,
                relativePath,
                payloadFactory(keyCheck.Value),
                keyCheck.Value,
                options.Value,
                cancellationToken)
            .ConfigureAwait(false);

        if (responseJson.IsFailure)
        {
            return responseJson.Error;
        }

        return responseJson.Value is null
            ? Result.Success(new ProviderOperationResult(reference, keyCheck.Value))
            : ProviderModelMapper.MapOperationResponse(responseJson.Value, reference, keyCheck.Value);
    }

    private async Task<Result<string?>> SendAsync(
        string operation,
        string relativePath,
        object payload,
        string normalizedIdempotencyKey,
        PaymentsOptions cfg,
        CancellationToken cancellationToken)
    {
        using Activity? activity = PaymentsProviderTelemetry.ActivitySource.StartActivity($"payments.provider.{operation}");
        activity?.SetTag("payments.provider", ProviderName);
        activity?.SetTag("payments.provider.mode", cfg.Mode.ToString());

        if (!Uri.TryCreate(cfg.BaseUrl, UriKind.Absolute, out Uri? baseUri))
        {
            return RecordFailure(operation, cfg.Mode, "invalid_base_url", "Payment provider base URL is not configured.");
        }

        using HttpRequestMessage httpRequest = new(HttpMethod.Post, new Uri(baseUri, relativePath));
        httpRequest.Headers.TryAddWithoutValidation(ProviderModelMapper.IdempotencyKeyHeaderName, normalizedIdempotencyKey);
        httpRequest.Content = new StringContent(
            JsonSerializer.Serialize(payload, ProviderModelMapper.JsonOptions),
            Encoding.UTF8,
            "application/json");

        if (cfg.Mode == PaymobProviderMode.Stub)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RecordSuccess(operation, cfg.Mode);
            return Result.Success<string?>(null);
        }

        if (string.IsNullOrWhiteSpace(cfg.SecretKey))
        {
            return RecordFailure(operation, cfg.Mode, "missing_secret_key", "Payment provider credentials are not configured.");
        }

        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Token", cfg.SecretKey);

        try
        {
            using HttpResponseMessage response = await httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return RecordFailure(
                    operation,
                    cfg.Mode,
                    $"http_{(int)response.StatusCode}",
                    $"Payment provider rejected '{operation}' with HTTP {(int)response.StatusCode}.");
            }

            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            RecordSuccess(operation, cfg.Mode);
            return Result.Success<string?>(body);
        }
        catch (HttpRequestException)
        {
            return RecordFailure(operation, cfg.Mode, "network_error", "Payment provider could not be reached.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return RecordFailure(operation, cfg.Mode, "timeout", "Payment provider call timed out.");
        }
    }

    private static Result<string> ValidateIdempotencyKey(string? idempotencyKey)
    {
        string normalized = idempotencyKey?.Trim() ?? string.Empty;
        return normalized.Length == 0 || normalized.Length > PaymentIntent.MaxIdempotencyKeyLength
            ? PaymentErrors.InvalidIdempotencyKey
            : Result.Success(normalized);
    }

    private static void RecordSuccess(string operation, PaymobProviderMode mode) =>
        PaymentsProviderTelemetry.ProviderCalls.Add(
            1,
            new KeyValuePair<string, object?>("provider", ProviderModelMapper.PaymobProviderName),
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("mode", mode.ToString()),
            new KeyValuePair<string, object?>("outcome", "ok"));

    private Error RecordFailure(string operation, PaymobProviderMode mode, string reason, string description)
    {
        PaymentsProviderTelemetry.ProviderCalls.Add(
            1,
            new KeyValuePair<string, object?>("provider", ProviderModelMapper.PaymobProviderName),
            new KeyValuePair<string, object?>("operation", operation),
            new KeyValuePair<string, object?>("mode", mode.ToString()),
            new KeyValuePair<string, object?>("outcome", "error"));
        PaymentsProviderTelemetry.ProviderCallFailed(logger, ProviderName, operation, reason);
        return Error.Failure("Payments.ProviderCallFailed", description);
    }
}
