using System.Collections.Concurrent;
using System.Reflection;
using System.Text.RegularExpressions;

using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Compact;
using Serilog.Parsing;

namespace Orbit.BuildingBlocks.Infrastructure.Observability;

/// <summary>Masks emails, Egyptian phone numbers, auth headers, cookies, and tokens in structured logs.</summary>
public static partial class PiiRedactor
{
    public const string RedactedValue = "[REDACTED]";
    public const string RedactedEmail = "[REDACTED_EMAIL]";
    public const string RedactedPhone = "[REDACTED_PHONE]";
    public const string RedactedToken = "[REDACTED_TOKEN]";

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    public static string RedactText(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value ?? string.Empty;
        }

        string result = JwtRegex().Replace(value, RedactedToken);
        result = BearerTokenRegex().Replace(result, $"$1 {RedactedToken}");
        result = UriCredentialsRegex().Replace(result, "$1://[REDACTED]@");
        result = ConnectionStringSecretRegex().Replace(result, $"$1={RedactedValue}");
        result = SessionCookieRegex().Replace(result, $"$1={RedactedValue}");
        result = SensitiveHeaderRegex().Replace(result, $"$1: {RedactedValue}");
        result = EmailRegex().Replace(result, RedactedEmail);
        result = EgyptianIntlPhoneRegex().Replace(result, RedactedPhone);
        result = EgyptianLocalMobileRegex().Replace(result, RedactedPhone);
        return result;
    }

    public static bool TryGetSensitivePlaceholder(string? propertyName, out string placeholder)
    {
        if (string.IsNullOrWhiteSpace(propertyName))
        {
            placeholder = RedactedValue;
            return false;
        }

        string normalized = propertyName.Trim().ToLowerInvariant();
        if (normalized is "email" or "e_mail" or "useremail" or "emailaddress" or "contactemail")
        {
            placeholder = RedactedEmail;
            return true;
        }

        if (normalized is "phone" or "phonenumber" or "phone_number" or "mobile" or "mobilenumber" or "msisdn")
        {
            placeholder = RedactedPhone;
            return true;
        }

        if (normalized is "token" or "accesstoken" or "access_token" or "refreshtoken" or "refresh_token"
            or "idtoken" or "id_token" or "jwt" or "bearer" or "bearertoken" or "clientsecret" or "client_secret")
        {
            placeholder = RedactedToken;
            return true;
        }

        if (normalized is "authorization" or "cookie" or "set-cookie" or "setcookie" or "cookieheader"
            or "password" or "passwd" or "secret" or "apikey" or "api_key" or "x-api-key"
            or "csrf" or "x-csrf" or "sessionid" or "session_id" or "sid")
        {
            placeholder = RedactedValue;
            return true;
        }

        if (normalized.Contains("password", StringComparison.Ordinal) ||
            normalized.Contains("secret", StringComparison.Ordinal) ||
            normalized.Contains("authorization", StringComparison.Ordinal) ||
            normalized.Contains("cookie", StringComparison.Ordinal) ||
            normalized.EndsWith("token", StringComparison.Ordinal))
        {
            placeholder = RedactedValue;
            return true;
        }

        placeholder = RedactedValue;
        return false;
    }

    [GeneratedRegex(@"[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.\-]+\.[a-zA-Z]{2,}", RegexOptions.CultureInvariant, 100)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?<![\w.])(?:\+20|0020)[\s\-]?(?:1[0125](?:[\s\-]?\d){8}|[2-9](?:[\s\-]?\d){7,8})(?!\w)", RegexOptions.CultureInvariant, 100)]
    private static partial Regex EgyptianIntlPhoneRegex();

    [GeneratedRegex(@"(?<![\w\d\-])01[0125](?:[\s\-]?\d){8}(?![\w\d])", RegexOptions.CultureInvariant, 100)]
    private static partial Regex EgyptianLocalMobileRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]*\b", RegexOptions.CultureInvariant, 100)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"\b(Bearer|Basic)\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"\b(Authorization|X-Api-Key|Set-Cookie|Cookie)\s*[:=]\s*[^\r\n;,""}]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex SensitiveHeaderRegex();

    [GeneratedRegex(@"(__Host-orbit\.sid|orbit\.sid)\s*=\s*[^\s;,""}]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex SessionCookieRegex();

    [GeneratedRegex(@"(https?|amqps?|postgres(?:ql)?|rediss?)://[^:\s/@]+:[^@\s]+@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex UriCredentialsRegex();

    [GeneratedRegex(@"\b(Password|Pwd|ClientSecret|SharedKey|AccountKey)\s*=\s*[^;\r\n""'}]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex ConnectionStringSecretRegex();

    internal static LogEventPropertyValue RedactPropertyValue(string? propertyName, LogEventPropertyValue value, int depth = 0)
    {
        if (depth > 8)
        {
            return new ScalarValue(RedactedValue);
        }

        if (PiiRedactor.TryGetSensitivePlaceholder(propertyName, out string placeholder))
        {
            return new ScalarValue(placeholder);
        }

        return value switch
        {
            ScalarValue { Value: string text } => new ScalarValue(RedactText(text)),
            ScalarValue scalar => scalar,
            StructureValue structure => new StructureValue(
                structure.Properties.Select(p => new LogEventProperty(p.Name, RedactPropertyValue(p.Name, p.Value, depth + 1))),
                structure.TypeTag),
            SequenceValue sequence => new SequenceValue(
                sequence.Elements.Select(e => RedactPropertyValue(propertyName, e, depth + 1))),
            DictionaryValue dictionary => new DictionaryValue(
                dictionary.Elements.Select(kvp =>
                {
                    string? keyText = kvp.Key.Value?.ToString();
                    return new KeyValuePair<ScalarValue, LogEventPropertyValue>(
                        kvp.Key,
                        RedactPropertyValue(keyText, kvp.Value, depth + 1));
                })),
            _ => value,
        };
    }

    internal static TimeSpan EffectiveTimeout => RegexTimeout;
}

/// <summary>Serilog destructuring policy masking sensitive properties and inline PII when logging objects (<c>{@Obj}</c>).</summary>
public sealed class PiiRedactingDestructuringPolicy : IDestructuringPolicy
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> PropertyCache = new();

    public bool TryDestructure(object value, ILogEventPropertyValueFactory propertyValueFactory, out LogEventPropertyValue result)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(propertyValueFactory);

        Type type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) ||
            type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true && !IsAnonymousType(type))
        {
            result = null!;
            return false;
        }

        PropertyInfo[] properties = PropertyCache.GetOrAdd(
            type,
            static t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                .ToArray());

        if (properties.Length == 0)
        {
            result = null!;
            return false;
        }

        List<LogEventProperty> destructured = new(properties.Length);
        foreach (PropertyInfo property in properties)
        {
            if (PiiRedactor.TryGetSensitivePlaceholder(property.Name, out string placeholder))
            {
                destructured.Add(new LogEventProperty(property.Name, new ScalarValue(placeholder)));
                continue;
            }

            object? rawValue;
            try
            {
                rawValue = property.GetValue(value);
            }
            catch (TargetInvocationException)
            {
                destructured.Add(new LogEventProperty(property.Name, new ScalarValue(PiiRedactor.RedactedValue)));
                continue;
            }

            LogEventPropertyValue created = propertyValueFactory.CreatePropertyValue(rawValue, destructureObjects: true);
            destructured.Add(new LogEventProperty(
                property.Name,
                PiiRedactor.RedactPropertyValue(property.Name, created)));
        }

        result = new StructureValue(destructured, IsAnonymousType(type) ? null : type.Name);
        return true;
    }

    private static bool IsAnonymousType(Type type) =>
        type.Name.StartsWith("<>f__AnonymousType", StringComparison.Ordinal);
}

/// <summary>Serilog enricher redacting sensitive property names and inline PII across all log properties.</summary>
public sealed class PiiRedactingEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(propertyFactory);

        if (logEvent.Properties.Count == 0)
        {
            return;
        }

        KeyValuePair<string, LogEventPropertyValue>[] snapshot = [.. logEvent.Properties];
        foreach ((string name, LogEventPropertyValue value) in snapshot)
        {
            LogEventPropertyValue redacted = PiiRedactor.RedactPropertyValue(name, value);
            if (!ReferenceEquals(redacted, value))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, redacted));
            }
        }
    }
}

/// <summary>Compact JSON Serilog formatter redacting message templates and exceptions before JSON encoding.</summary>
public sealed class RedactingCompactJsonFormatter : ITextFormatter
{
    private static readonly MessageTemplateParser TemplateParser = new();
    private readonly RenderedCompactJsonFormatter _inner = new();

    public void Format(LogEvent logEvent, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(output);

        string originalTemplate = logEvent.MessageTemplate.Text;
        string redactedTemplateText = PiiRedactor.RedactText(originalTemplate);
        bool templateChanged = !string.Equals(originalTemplate, redactedTemplateText, StringComparison.Ordinal);

        Exception? sanitizedException = SanitizeException(logEvent.Exception);

        if (!templateChanged && ReferenceEquals(sanitizedException, logEvent.Exception))
        {
            _inner.Format(logEvent, output);
            return;
        }

        MessageTemplate template = templateChanged
            ? TemplateParser.Parse(redactedTemplateText)
            : logEvent.MessageTemplate;

        var sanitizedEvent = new LogEvent(
            logEvent.Timestamp,
            logEvent.Level,
            sanitizedException,
            template,
            logEvent.Properties.Select(kvp => new LogEventProperty(
                kvp.Key,
                PiiRedactor.RedactPropertyValue(kvp.Key, kvp.Value))),
            logEvent.TraceId ?? default,
            logEvent.SpanId ?? default);

        _inner.Format(sanitizedEvent, output);
    }

    private static Exception? SanitizeException(Exception? exception)
    {
        if (exception is null)
        {
            return null;
        }

        string raw = exception.ToString();
        string redacted = PiiRedactor.RedactText(raw);
        return string.Equals(raw, redacted, StringComparison.Ordinal)
            ? exception
            : new RedactedLogException(PiiRedactor.RedactText(exception.Message), redacted);
    }

    private sealed class RedactedLogException(string message, string fullText) : Exception(message)
    {
        public override string ToString() => fullText;
    }
}
