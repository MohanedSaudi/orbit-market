using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Orbit.BuildingBlocks.Domain;

[SuppressMessage(
    "Naming",
    "CA1716:Identifiers should not match keywords",
    Justification = "Domain Error primitive name is mandated by docs/spec/01-architecture-rules.md for this C#-only codebase.")]
public sealed record Error(string Code, string Description, ErrorType Type)
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> EmptyValidationErrors =
        FrozenDictionary<string, IReadOnlyList<string>>.Empty;

    public static readonly Error None = new(string.Empty, string.Empty, ErrorType.Failure);

    public IReadOnlyDictionary<string, IReadOnlyList<string>> ValidationErrors { get; private init; } =
        EmptyValidationErrors;

    public static Error Validation(string code, string description) =>
        new(code, description, ErrorType.Validation);

    public static Error Validation(
        string code,
        string description,
        IReadOnlyDictionary<string, IReadOnlyList<string>> validationErrors)
    {
        ArgumentNullException.ThrowIfNull(validationErrors);

        IReadOnlyDictionary<string, IReadOnlyList<string>> snapshot = validationErrors.Count == 0
            ? EmptyValidationErrors
            : validationErrors.ToFrozenDictionary(
                static pair => pair.Key,
                static pair => (IReadOnlyList<string>)(pair.Value is null
                    ? ImmutableArray<string>.Empty
                    : ImmutableArray.CreateRange(pair.Value)),
                StringComparer.Ordinal);

        return new Error(code, description, ErrorType.Validation)
        {
            ValidationErrors = snapshot
        };
    }

    public static Error NotFound(string code, string description) =>
        new(code, description, ErrorType.NotFound);

    public static Error Conflict(string code, string description) =>
        new(code, description, ErrorType.Conflict);

    public static Error Unauthorized(string code, string description) =>
        new(code, description, ErrorType.Unauthorized);

    public static Error Forbidden(string code, string description) =>
        new(code, description, ErrorType.Forbidden);

    public static Error Failure(string code, string description) =>
        new(code, description, ErrorType.Failure);

    public bool Equals(Error? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return string.Equals(Code, other.Code, StringComparison.Ordinal)
            && string.Equals(Description, other.Description, StringComparison.Ordinal)
            && Type == other.Type
            && ValidationErrorsEqual(ValidationErrors, other.ValidationErrors);
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Code, StringComparer.Ordinal);
        hash.Add(Description, StringComparer.Ordinal);
        hash.Add(Type);
        hash.Add(ValidationErrors.Count);

        if (ValidationErrors.Count > 0)
        {
            foreach (string key in ValidationErrors.Keys.Order(StringComparer.Ordinal))
            {
                hash.Add(key, StringComparer.Ordinal);
                foreach (string message in ValidationErrors[key])
                {
                    hash.Add(message, StringComparer.Ordinal);
                }
            }
        }

        return hash.ToHashCode();
    }

    private static bool ValidationErrorsEqual(
        IReadOnlyDictionary<string, IReadOnlyList<string>> left,
        IReadOnlyDictionary<string, IReadOnlyList<string>> right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.Count != right.Count)
        {
            return false;
        }

        foreach ((string key, IReadOnlyList<string> leftMessages) in left)
        {
            if (!right.TryGetValue(key, out IReadOnlyList<string>? rightMessages)
                || !leftMessages.SequenceEqual(rightMessages, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
