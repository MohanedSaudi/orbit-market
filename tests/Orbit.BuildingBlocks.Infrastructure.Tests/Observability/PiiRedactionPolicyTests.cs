using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

using Orbit.BuildingBlocks.Infrastructure.Observability;

using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Orbit.BuildingBlocks.Infrastructure.Tests.Observability;

public sealed class PiiRedactionPolicyTests
{
    [Fact]
    public void StructuredLog_MasksEmails_EgyptianPhones_Tokens_Headers_AndCookies()
    {
        var sink = new InMemoryLogEventSink();
        using Logger logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .Destructure.With<PiiRedactingDestructuringPolicy>()
            .Enrich.With<CorrelationIdEnricher>()
            .Enrich.With<PiiRedactingEnricher>()
            .WriteTo.Sink(sink)
            .CreateLogger();

        using IDisposable correlationScope = OrbitCorrelationContext.BeginScope("corr-pii-test-001");

        var payload = new
        {
            Email = "buyer.cairo@orbit.eg",
            PhoneNumber = "+201012345678",
            LocalMobile = "01198765432",
            Authorization = "Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJ1MSJ9.sig123",
            Cookie = "__Host-orbit.sid=super-secret-session-cookie; Path=/",
            RefreshToken = "rt-secret-999",
            OrderCode = "ORD-2026-0001",
            Note = "Call 01234567890 or +20 15 1234 5678 or mail support@orbit.eg with Bearer tok_abc_123"
        };

        logger.Information(
            "Processing {Email} phone {Phone} header {Authorization} cookie {Cookie} payload {@Payload}",
            "inline.user@example.com",
            "01098765432",
            "Bearer eyJhbGciOiJSUzI1NiJ9.eyJpc3MiOiJrYyJ9.abc",
            "__Host-orbit.sid=session-secret-xyz",
            payload);

        LogEvent logEvent = Assert.Single(sink.Events);
        string rendered = logEvent.RenderMessage(CultureInfo.InvariantCulture);

        using var writer = new StringWriter();
        new RedactingCompactJsonFormatter().Format(logEvent, writer);
        string json = writer.ToString();

        // Confirm structured JSON output is valid JSON
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.Equal("corr-pii-test-001", doc.RootElement.GetProperty("CorrelationId").GetString());

        // Ensure zero plaintext PII leaks anywhere in rendered message or serialized JSON
        string[] forbiddenPlaintext =
        [
            "buyer.cairo@orbit.eg",
            "inline.user@example.com",
            "support@orbit.eg",
            "+201012345678",
            "01198765432",
            "01098765432",
            "01234567890",
            "+20 15 1234 5678",
            "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9",
            "eyJhbGciOiJSUzI1NiJ9",
            "super-secret-session-cookie",
            "session-secret-xyz",
            "rt-secret-999",
            "tok_abc_123"
        ];

        foreach (string secret in forbiddenPlaintext)
        {
            Assert.DoesNotContain(secret, rendered, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, json, StringComparison.Ordinal);
        }

        // Non-PII business identifiers and CorrelationId must be preserved
        Assert.Contains("ORD-2026-0001", json, StringComparison.Ordinal);
        Assert.Contains("[REDACTED", json, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactText_PreservesTraceIds_Guids_AndTimestamps_WhileMaskingPii()
    {
        Guid correlationGuid = Guid.Parse("0193a8f2-1234-7000-8000-010123456789");
        using var activity = new Activity("test.redact");
        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.Start();
        try
        {
            string input =
                $"Trace={activity.Id} Id={correlationGuid} Time=2026-11-30T14:52:01Z " +
                "Email=ali@orbit.eg Phone=+201001122334 Mobile=01555667788 " +
                "Authorization: Bearer eyJhbGciOiJub25lIn0.eyJzdWIiOiIxIn0.sig " +
                "Set-Cookie: __Host-orbit.sid=secret123; HttpOnly";

            string redacted = PiiRedactor.RedactText(input);

            Assert.Contains(activity.Id!, redacted, StringComparison.Ordinal);
            Assert.Contains(correlationGuid.ToString(), redacted, StringComparison.Ordinal);
            Assert.Contains("2026-11-30T14:52:01Z", redacted, StringComparison.Ordinal);

            Assert.DoesNotContain("ali@orbit.eg", redacted, StringComparison.Ordinal);
            Assert.DoesNotContain("+201001122334", redacted, StringComparison.Ordinal);
            Assert.DoesNotContain("01555667788", redacted, StringComparison.Ordinal);
            Assert.DoesNotContain("eyJhbGciOiJub25lIn0", redacted, StringComparison.Ordinal);
            Assert.DoesNotContain("secret123", redacted, StringComparison.Ordinal);
        }
        finally
        {
            activity.Stop();
        }
    }

    [Fact]
    public void RedactingCompactJsonFormatter_MasksInterpolatedTemplateAndExceptionPii_WithoutBreakingJson()
    {
        var sink = new InMemoryLogEventSink();
        using Logger logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .Destructure.With<PiiRedactingDestructuringPolicy>()
            .Enrich.With<PiiRedactingEnricher>()
            .WriteTo.Sink(sink)
            .CreateLogger();

        var exception = new InvalidOperationException("Auth failed for user@orbit.eg with Bearer tok_987 and amqp://admin:pass123@rabbit");
#pragma warning disable CA2254 // Intentional interpolation test for defense-in-depth redaction
        logger.Error(exception, $"Interpolated failure for 01011223344");
#pragma warning restore CA2254

        LogEvent logEvent = Assert.Single(sink.Events);
        using var writer = new StringWriter();
        new RedactingCompactJsonFormatter().Format(logEvent, writer);
        string json = writer.ToString();

        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.DoesNotContain("user@orbit.eg", json, StringComparison.Ordinal);
        Assert.DoesNotContain("tok_987", json, StringComparison.Ordinal);
        Assert.DoesNotContain("pass123", json, StringComparison.Ordinal);
        Assert.DoesNotContain("01011223344", json, StringComparison.Ordinal);
        Assert.Contains("[REDACTED", doc.RootElement.GetProperty("@x").GetString()!, StringComparison.Ordinal);
    }

    private sealed class InMemoryLogEventSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
