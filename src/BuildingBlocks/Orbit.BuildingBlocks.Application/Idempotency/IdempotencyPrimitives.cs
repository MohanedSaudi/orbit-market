using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Tracing;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Idempotency;

/// <summary>Configuration for HTTP <c>Idempotency-Key</c> storage and retry headers.</summary>
public sealed class IdempotencyOptions
{
    public static readonly TimeSpan DefaultTimeToLive = TimeSpan.FromHours(24);

    public static readonly TimeSpan DefaultInProgressTimeout = TimeSpan.FromSeconds(60);

    public const int DefaultRetryAfterSeconds = 2;

    public const int MaxKeyLength = 256;

    public const int MaxScopeLength = 256;

    public TimeSpan TimeToLive { get; set; } = DefaultTimeToLive;

    public TimeSpan InProgressTimeout { get; set; } = DefaultInProgressTimeout;

    public int RetryAfterSeconds { get; set; } = DefaultRetryAfterSeconds;
}

/// <summary>Well-known domain/application error definitions for HTTP idempotency violations.</summary>
public static class IdempotencyErrors
{
    public const string MissingKeyCode = "Idempotency.MissingKey";

    public const string InvalidKeyCode = "Idempotency.InvalidKey";

    public const string InProgressCode = "Idempotency.InProgress";

    public const string PayloadMismatchCode = "Idempotency.PayloadMismatch";

    public static readonly Error MissingKey = Error.Validation(
        MissingKeyCode,
        "The Idempotency-Key header is required for this operation.");

    public static readonly Error InvalidKey = Error.Validation(
        InvalidKeyCode,
        $"The Idempotency-Key header is invalid or exceeds the maximum length of {IdempotencyOptions.MaxKeyLength} characters.");

    public static readonly Error InProgress = Error.Conflict(
        InProgressCode,
        "A request with this Idempotency-Key is currently in progress. Retry after the indicated delay.");

    public static readonly Error PayloadMismatch = Error.Validation(
        PayloadMismatchCode,
        "The Idempotency-Key was already used with a different request payload.");
}

/// <summary>Computes a canonical lowercase SHA-256 hex digest of an idempotent command payload.</summary>
public interface IIdempotencyRequestHasher
{
    string ComputeHash(IIdempotentCommand command);
}

/// <summary>
/// Serializes a command's runtime payload to canonical UTF-8 JSON (recursively sorting object keys ordinally
/// and stripping <see cref="IIdempotentCommand"/> metadata) and returns its 64-char lowercase SHA-256 hex digest.
/// </summary>
public sealed class CanonicalJsonIdempotencyRequestHasher : IIdempotencyRequestHasher
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> ExcludedRootProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(IIdempotentCommand.IdempotencyKey),
        nameof(IIdempotentCommand.IdempotencyScope)
    };

    public static CanonicalJsonIdempotencyRequestHasher Instance { get; } = new();

    public string ComputeHash(IIdempotentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        JsonNode? root = JsonSerializer.SerializeToNode(command, command.GetType(), SerializerOptions);
        if (root is JsonObject rootObject)
        {
            List<string> toRemove = [.. rootObject.Select(static kvp => kvp.Key).Where(ExcludedRootProperties.Contains)];
            foreach (string propertyName in toRemove)
            {
                rootObject.Remove(propertyName);
            }
        }

        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            WriteCanonicalNode(writer, root);
        }

        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(buffer.WrittenSpan, digest);
        return Convert.ToHexStringLower(digest);
    }

    private static void WriteCanonicalNode(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case null:
                writer.WriteNullValue();
                break;

            case JsonObject obj:
                writer.WriteStartObject();
                foreach (KeyValuePair<string, JsonNode?> property in obj.OrderBy(static kvp => kvp.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Key);
                    WriteCanonicalNode(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonArray array:
                writer.WriteStartArray();
                foreach (JsonNode? item in array)
                {
                    WriteCanonicalNode(writer, item);
                }

                writer.WriteEndArray();
                break;

            default:
                node.WriteTo(writer);
                break;
        }
    }
}

/// <summary>Serialized persistence representation of a completed <see cref="Result"/> or <see cref="Result{TValue}"/>.</summary>
public sealed record SerializedIdempotencyResult(
    bool IsSuccess,
    string? ResponsePayload,
    string? ErrorCode,
    string? ErrorDescription,
    int? ErrorType,
    string? ErrorValidationErrors);

/// <summary>Serializes and reconstructs <see cref="Result"/> and <see cref="Result{TValue}"/> responses for idempotent replay.</summary>
public static class IdempotencyResultSerializer
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private static readonly ConcurrentDictionary<Type, IResultCodec> Codecs = new();

    public static SerializedIdempotencyResult Serialize<TResponse>(TResponse response)
        where TResponse : Result
    {
        ArgumentNullException.ThrowIfNull(response);

        if (response.IsSuccess)
        {
            string? payload = GetCodec(typeof(TResponse)).SerializeSuccessValue(response);
            return new SerializedIdempotencyResult(
                IsSuccess: true,
                ResponsePayload: payload,
                ErrorCode: null,
                ErrorDescription: null,
                ErrorType: null,
                ErrorValidationErrors: null);
        }

        string? validationErrors = response.Error.ValidationErrors.Count > 0
            ? JsonSerializer.Serialize(response.Error.ValidationErrors, SerializerOptions)
            : null;

        return new SerializedIdempotencyResult(
            IsSuccess: false,
            ResponsePayload: null,
            ErrorCode: response.Error.Code,
            ErrorDescription: response.Error.Description,
            ErrorType: (int)response.Error.Type,
            ErrorValidationErrors: validationErrors);
    }

    public static TResponse Deserialize<TResponse>(SerializedIdempotencyResult serialized)
        where TResponse : Result
    {
        ArgumentNullException.ThrowIfNull(serialized);

        if (serialized.IsSuccess)
        {
            return (TResponse)GetCodec(typeof(TResponse)).DeserializeSuccess(serialized.ResponsePayload);
        }

        string code = serialized.ErrorCode ?? "Idempotency.DeserializationError";
        string description = serialized.ErrorDescription ?? "Stored idempotency error had no description.";
        var errorType = (ErrorType)(serialized.ErrorType ?? (int)ErrorType.Failure);

        Error error;
        if (!string.IsNullOrWhiteSpace(serialized.ErrorValidationErrors))
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string[]>>(serialized.ErrorValidationErrors, SerializerOptions);
            if (dict is { Count: > 0 })
            {
                IReadOnlyDictionary<string, IReadOnlyList<string>> mapped = dict.ToDictionary(
                    static kvp => kvp.Key,
                    static kvp => (IReadOnlyList<string>)kvp.Value,
                    StringComparer.Ordinal);
                error = Error.Validation(code, description, mapped);
            }
            else
            {
                error = new Error(code, description, errorType);
            }
        }
        else
        {
            error = new Error(code, description, errorType);
        }

        return ResultFailureFactory<TResponse>.Failure(error);
    }

    private static IResultCodec GetCodec(Type responseType) =>
        Codecs.GetOrAdd(responseType, static type =>
        {
            if (type == typeof(Result))
            {
                return NonGenericResultCodec.Instance;
            }

            Type valueType = type.GetGenericArguments()[0];
            return (IResultCodec)Activator.CreateInstance(typeof(GenericResultCodec<>).MakeGenericType(valueType))!;
        });

    private interface IResultCodec
    {
        string? SerializeSuccessValue(Result result);

        Result DeserializeSuccess(string? payloadJson);
    }

    private sealed class NonGenericResultCodec : IResultCodec
    {
        public static NonGenericResultCodec Instance { get; } = new();

        public string? SerializeSuccessValue(Result result) => null;

        public Result DeserializeSuccess(string? payloadJson) => Result.Success();
    }

    private sealed class GenericResultCodec<TValue> : IResultCodec
    {
        public string? SerializeSuccessValue(Result result)
        {
            var typed = (Result<TValue>)result;
            return JsonSerializer.Serialize(typed.Value, SerializerOptions);
        }

        public Result DeserializeSuccess(string? payloadJson)
        {
            TValue? value = payloadJson is null
                ? default
                : JsonSerializer.Deserialize<TValue>(payloadJson, SerializerOptions);
            return Result.Success(value!);
        }
    }
}

/// <summary>Scoped per-request execution metadata recorded by <see cref="IdempotencyBehavior{TRequest, TResponse}"/> for HTTP presentation headers.</summary>
public interface IIdempotencyExecutionContext
{
    string? IdempotencyKey { get; }

    bool WasReplayed { get; }

    int? RetryAfterSeconds { get; }

    void Record(string idempotencyKey, bool wasReplayed, int? retryAfterSeconds = null);
}

internal sealed class IdempotencyExecutionContext : IIdempotencyExecutionContext
{
    public string? IdempotencyKey { get; private set; }

    public bool WasReplayed { get; private set; }

    public int? RetryAfterSeconds { get; private set; }

    public void Record(string idempotencyKey, bool wasReplayed, int? retryAfterSeconds = null)
    {
        IdempotencyKey = idempotencyKey;
        WasReplayed = wasReplayed;
        RetryAfterSeconds = retryAfterSeconds;
    }
}

/// <summary>Associates a command assembly with its module-scoped <see cref="IIdempotencyStore"/> service type.</summary>
public sealed record ModuleIdempotencyStoreRegistration(Assembly RequestAssembly, Type StoreServiceType);

/// <summary>Resolves the module-scoped <see cref="IIdempotencyStore"/> for an idempotent command type.</summary>
public interface IIdempotencyStoreResolver
{
    IIdempotencyStore Resolve(Type requestType, IServiceProvider serviceProvider);
}

internal sealed class ModuleIdempotencyStoreResolver : IIdempotencyStoreResolver
{
    private readonly Dictionary<Assembly, Type> _byAssembly = [];

    public ModuleIdempotencyStoreResolver(IEnumerable<ModuleIdempotencyStoreRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);

        foreach (ModuleIdempotencyStoreRegistration registration in registrations)
        {
            if (_byAssembly.TryGetValue(registration.RequestAssembly, out Type? existing))
            {
                if (existing != registration.StoreServiceType)
                {
                    throw new InvalidOperationException(
                        $"Assembly '{registration.RequestAssembly.GetName().Name}' already registered idempotency store '{existing.Name}'; "
                        + $"cannot also register '{registration.StoreServiceType.Name}'.");
                }

                continue;
            }

            _byAssembly[registration.RequestAssembly] = registration.StoreServiceType;
        }
    }

    public IIdempotencyStore Resolve(Type requestType, IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(requestType);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        if (_byAssembly.TryGetValue(requestType.Assembly, out Type? storeType))
        {
            return (IIdempotencyStore)serviceProvider.GetRequiredService(storeType);
        }

        return serviceProvider.GetRequiredService<IIdempotencyStore>();
    }
}

/// <summary>OpenTelemetry metrics for the HTTP idempotency pipeline behavior.</summary>
public static class IdempotencyTelemetry
{
    public const string OutcomesCounterName = "orbit.idempotency.outcomes";

    private static readonly Meter Meter = new(DispatcherTelemetry.MeterName);

    internal static readonly Counter<long> Outcomes = Meter.CreateCounter<long>(
        OutcomesCounterName,
        unit: "{request}",
        description: "Outcomes of idempotent command pipeline checks.");
}

public static class IdempotencyApplicationServiceCollectionExtensions
{
    /// <summary>Registers canonical SHA-256 request hashing, scoped execution context, and multi-module store resolution.</summary>
    public static IServiceCollection AddOrbitIdempotency(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IIdempotencyRequestHasher>(CanonicalJsonIdempotencyRequestHasher.Instance);
        services.TryAddSingleton<IIdempotencyStoreResolver, ModuleIdempotencyStoreResolver>();
        services.TryAddScoped<IIdempotencyExecutionContext, IdempotencyExecutionContext>();
        return services;
    }

    /// <summary>Binds all idempotent commands in <typeparamref name="TRequestAssemblyMarker"/>'s assembly to <typeparamref name="TStore"/>.</summary>
    public static IServiceCollection AddModuleIdempotencyStore<TRequestAssemblyMarker, TStore>(
        this IServiceCollection services)
        where TStore : class, IIdempotencyStore
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOrbitIdempotency();
        services.AddSingleton(new ModuleIdempotencyStoreRegistration(typeof(TRequestAssemblyMarker).Assembly, typeof(TStore)));
        return services;
    }
}
