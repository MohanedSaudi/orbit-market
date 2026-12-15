using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Infrastructure.Providers;

internal enum BankTransferProviderMode
{
    Stub = 0,
    Sandbox = 1,
}

internal sealed class BankTransferOptions
{
    public const string SectionName = "Payments:BankTransfer";

    public BankTransferProviderMode Mode { get; set; } = BankTransferProviderMode.Stub;

    public string BaseUrl { get; set; } = "https://payouts.bank.orbit.local";

    public string ApiKey { get; set; } = string.Empty;

    public string IdempotencyKeyHeaderName { get; set; } = "Idempotency-Key";

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(15);
}

internal sealed class BankTransferGateway(
    HttpClient httpClient,
    IOptions<BankTransferOptions> options,
    ILogger<BankTransferGateway> logger) : IBankTransferGateway
{
    private const string DispatchBatchPath = "/v1/payout-batches";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    public string ProviderName => "bank-transfer";

    public async Task<Result<BankTransferBatchResult>> DispatchBatchAsync(
        BankTransferBatchRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string normalizedBatchKey = request.BatchIdempotencyKey?.Trim() ?? string.Empty;
        if (normalizedBatchKey.Length == 0 || normalizedBatchKey.Length > PayoutBatch.MaxIdempotencyKeyLength)
        {
            return PayoutErrors.InvalidIdempotencyKey;
        }

        if (request.Lines.Count == 0)
        {
            return PayoutErrors.NoEligibleVendors;
        }

        BankTransferOptions cfg = options.Value;
        using Activity? activity = PaymentsProviderTelemetry.ActivitySource.StartActivity("payments.bank_transfer.dispatch_batch");
        activity?.SetTag("payments.provider", ProviderName);
        activity?.SetTag("payments.provider.mode", cfg.Mode.ToString());
        activity?.SetTag("payments.payout_batch.id", request.BatchId.Value);
        activity?.SetTag("payments.payout_batch.line_count", request.Lines.Count);

        if (cfg.Mode == BankTransferProviderMode.Stub)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<BankTransferLineResult> stubResults = request.Lines
                .Select(line => new BankTransferLineResult(
                    line.LineId,
                    Accepted: true,
                    BankTransferReference: $"bank_stub_{line.LineId.Value:N}",
                    FailureReason: null))
                .ToList();

            RecordSuccess(cfg.Mode);
            return Result.Success(new BankTransferBatchResult(normalizedBatchKey, stubResults));
        }

        if (!Uri.TryCreate(cfg.BaseUrl, UriKind.Absolute, out Uri? baseUri))
        {
            return RecordFailure(cfg.Mode, "invalid_base_url", "Bank transfer gateway base URL is not configured.");
        }

        if (string.IsNullOrWhiteSpace(cfg.ApiKey))
        {
            return RecordFailure(cfg.Mode, "missing_api_key", "Bank transfer gateway credentials are not configured.");
        }

        object payload = new
        {
            batchId = request.BatchId.Value,
            batchIdempotencyKey = normalizedBatchKey,
            currency = request.Currency.Code,
            lines = request.Lines.Select(line => new
            {
                lineId = line.LineId.Value,
                vendorId = line.VendorId,
                lineIdempotencyKey = line.LineIdempotencyKey,
                amountMinorUnits = line.Amount.MinorUnits,
                currency = line.Amount.Currency.Code,
                accountHolderName = line.AccountHolderName,
                bankName = line.BankName,
                iban = line.Iban,
                swiftBic = line.SwiftBic,
            }),
        };

        string headerName = string.IsNullOrWhiteSpace(cfg.IdempotencyKeyHeaderName)
            ? "Idempotency-Key"
            : cfg.IdempotencyKeyHeaderName.Trim();

        using HttpRequestMessage httpRequest = new(HttpMethod.Post, new Uri(baseUri, DispatchBatchPath));
        httpRequest.Headers.TryAddWithoutValidation(headerName, normalizedBatchKey);
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
        httpRequest.Content = new StringContent(
            JsonSerializer.Serialize(payload, JsonOptions),
            Encoding.UTF8,
            "application/json");

        try
        {
            using HttpResponseMessage response = await httpClient
                .SendAsync(httpRequest, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return RecordFailure(
                    cfg.Mode,
                    $"http_{(int)response.StatusCode}",
                    $"Bank transfer gateway rejected batch '{normalizedBatchKey}' with HTTP {(int)response.StatusCode}.");
            }

            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            SandboxBatchResponse? parsed = JsonSerializer.Deserialize<SandboxBatchResponse>(body, JsonOptions);
            if (parsed?.Results is null)
            {
                return RecordFailure(cfg.Mode, "invalid_response", "Bank transfer gateway returned an unreadable batch response.");
            }

            List<BankTransferLineResult> mapped = parsed.Results
                .Select(r => new BankTransferLineResult(
                    PayoutLineId.From(r.LineId),
                    r.Accepted,
                    r.BankTransferReference,
                    r.FailureReason))
                .ToList();

            RecordSuccess(cfg.Mode);
            return Result.Success(new BankTransferBatchResult(
                string.IsNullOrWhiteSpace(parsed.BatchIdempotencyKey) ? normalizedBatchKey : parsed.BatchIdempotencyKey,
                mapped));
        }
        catch (HttpRequestException)
        {
            return RecordFailure(cfg.Mode, "network_error", "Bank transfer gateway could not be reached.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return RecordFailure(cfg.Mode, "timeout", "Bank transfer gateway call timed out.");
        }
        catch (JsonException)
        {
            return RecordFailure(cfg.Mode, "invalid_json", "Bank transfer gateway returned malformed JSON.");
        }
    }

    private void RecordSuccess(BankTransferProviderMode mode) =>
        PaymentsProviderTelemetry.ProviderCalls.Add(
            1,
            new KeyValuePair<string, object?>("provider", ProviderName),
            new KeyValuePair<string, object?>("operation", "dispatch_payout_batch"),
            new KeyValuePair<string, object?>("mode", mode.ToString()),
            new KeyValuePair<string, object?>("outcome", "ok"));

    private Error RecordFailure(BankTransferProviderMode mode, string reason, string description)
    {
        PaymentsProviderTelemetry.ProviderCalls.Add(
            1,
            new KeyValuePair<string, object?>("provider", ProviderName),
            new KeyValuePair<string, object?>("operation", "dispatch_payout_batch"),
            new KeyValuePair<string, object?>("mode", mode.ToString()),
            new KeyValuePair<string, object?>("outcome", "error"));
        PaymentsProviderTelemetry.ProviderCallFailed(logger, ProviderName, "dispatch_payout_batch", reason);
        return Error.Failure("Payments.BankTransferFailed", description);
    }

    private sealed class SandboxBatchResponse
    {
        public string? BatchIdempotencyKey { get; init; }

        public List<SandboxLineResult>? Results { get; init; }
    }

    private sealed class SandboxLineResult
    {
        public Guid LineId { get; init; }

        public bool Accepted { get; init; }

        public string? BankTransferReference { get; init; }

        public string? FailureReason { get; init; }
    }
}
