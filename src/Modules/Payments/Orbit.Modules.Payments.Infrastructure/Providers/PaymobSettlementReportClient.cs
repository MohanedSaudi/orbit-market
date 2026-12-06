using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Reconciliation;

namespace Orbit.Modules.Payments.Infrastructure.Providers;

internal sealed class PaymobSettlementReportClient(
    HttpClient httpClient,
    IOptions<PaymentsOptions> options,
    ILogger<PaymobSettlementReportClient> logger) : IProviderSettlementReportClient
{
    private const string SettlementReportPath = "/api/acceptance/settlements/report";

    public string ProviderName => ProviderModelMapper.PaymobProviderName;

    public async Task<Result<IReadOnlyList<ProviderSettlementLine>>> FetchDailySettlementReportAsync(
        DateOnly reportDate,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        PaymentsOptions cfg = options.Value;
        using Activity? activity = PaymentsProviderTelemetry.ActivitySource.StartActivity("payments.provider.settlement_report");
        activity?.SetTag("payments.provider", ProviderName);
        activity?.SetTag("payments.provider.mode", cfg.Mode.ToString());
        activity?.SetTag("payments.reconciliation.report_date", reportDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        activity?.SetTag("payments.currency", currencyCode);

        if (cfg.Mode == PaymobProviderMode.Stub)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Result.Success<IReadOnlyList<ProviderSettlementLine>>([]);
        }

        if (!Uri.TryCreate(cfg.BaseUrl, UriKind.Absolute, out Uri? baseUri))
        {
            PaymentsProviderTelemetry.ProviderCallFailed(logger, ProviderName, "settlement_report", "invalid_base_url");
            return Error.Failure("Payments.ProviderCallFailed", "Payment provider base URL is not configured.");
        }

        if (string.IsNullOrWhiteSpace(cfg.SecretKey))
        {
            PaymentsProviderTelemetry.ProviderCallFailed(logger, ProviderName, "settlement_report", "missing_secret_key");
            return Error.Failure("Payments.ProviderCallFailed", "Payment provider credentials are not configured.");
        }

        string query = $"{SettlementReportPath}?date={reportDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}&currency={Uri.EscapeDataString(currencyCode)}";
        using HttpRequestMessage httpRequest = new(HttpMethod.Get, new Uri(baseUri, query));
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Token", cfg.SecretKey);

        try
        {
            using HttpResponseMessage response = await httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                PaymentsProviderTelemetry.ProviderCallFailed(logger, ProviderName, "settlement_report", $"http_{(int)response.StatusCode}");
                return Error.Failure(
                    "Payments.ProviderCallFailed",
                    $"Payment provider rejected settlement report query with HTTP {(int)response.StatusCode}.");
            }

            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ParseReportJson(body, currencyCode);
        }
        catch (HttpRequestException)
        {
            PaymentsProviderTelemetry.ProviderCallFailed(logger, ProviderName, "settlement_report", "network_error");
            return Error.Failure("Payments.ProviderCallFailed", "Payment provider settlement report endpoint could not be reached.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            PaymentsProviderTelemetry.ProviderCallFailed(logger, ProviderName, "settlement_report", "timeout");
            return Error.Failure("Payments.ProviderCallFailed", "Payment provider settlement report call timed out.");
        }
    }

    private static Result<IReadOnlyList<ProviderSettlementLine>> ParseReportJson(string body, string fallbackCurrency)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("transactions", out JsonElement txArray) || txArray.ValueKind != JsonValueKind.Array)
            {
                return Result.Success<IReadOnlyList<ProviderSettlementLine>>([]);
            }

            List<ProviderSettlementLine> lines = [];
            foreach (JsonElement item in txArray.EnumerateArray())
            {
                string txId = item.TryGetProperty("transaction_id", out JsonElement idProp)
                    ? idProp.GetString() ?? string.Empty
                    : string.Empty;
                string opType = item.TryGetProperty("operation_type", out JsonElement opProp)
                    ? opProp.GetString() ?? "Capture"
                    : "Capture";
                long amountMinorUnits = item.TryGetProperty("amount_cents", out JsonElement amtProp)
                    ? amtProp.GetInt64()
                    : 0L;
                string currency = item.TryGetProperty("currency", out JsonElement curProp)
                    ? curProp.GetString() ?? fallbackCurrency
                    : fallbackCurrency;
                DateTimeOffset settledAt = item.TryGetProperty("settled_at", out JsonElement atProp)
                    && DateTimeOffset.TryParse(atProp.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed)
                    ? parsed.ToUniversalTime()
                    : DateTimeOffset.MinValue;

                lines.Add(new ProviderSettlementLine(txId, opType, amountMinorUnits, currency, settledAt));
            }

            return Result.Success<IReadOnlyList<ProviderSettlementLine>>(lines);
        }
        catch (JsonException)
        {
            return Error.Failure("Payments.ProviderInvalidSettlementReport", "Provider settlement report JSON was malformed.");
        }
    }
}
