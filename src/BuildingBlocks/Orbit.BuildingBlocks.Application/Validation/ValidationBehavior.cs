using FluentValidation;
using FluentValidation.Results;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Validation;

public static class ValidationBehaviorErrors
{
    /// <summary>Error code used when more than one validation rule fails.</summary>
    public const string AggregateCode = "Validation.Failed";

    /// <summary>
    /// Aggregates failures into one <see cref="ErrorType.Validation"/> error: a single failure keeps its own code,
    /// several use <see cref="AggregateCode"/>. Preserves grouped per-property messages in <see cref="Error.ValidationErrors"/>
    /// and a summary description of every "Property: message" pair.
    /// </summary>
    internal static Error From(IReadOnlyList<ValidationFailure> failures)
    {
        var grouped = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var group in failures.GroupBy(static failure => failure.PropertyName ?? string.Empty, StringComparer.Ordinal))
        {
            grouped[group.Key] = [.. group.Select(static failure => failure.ErrorMessage)];
        }

        var description = string.Join(
            "; ",
            failures.Select(static failure => string.IsNullOrEmpty(failure.PropertyName)
                ? failure.ErrorMessage
                : $"{failure.PropertyName}: {failure.ErrorMessage}"));

        return Error.Validation(
            failures.Count == 1 ? failures[0].ErrorCode : AggregateCode,
            description,
            grouped);
    }
}

/// <summary>Runs every FluentValidation validator for the request and short-circuits with all failures.</summary>
internal sealed class ValidationBehavior<TRequest, TResponse>(
    IEnumerable<IValidator<TRequest>> validators) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    public Task<TResponse> HandleAsync(
        TRequest request,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        var registered = validators as IValidator<TRequest>[] ?? [.. validators];
        return registered.Length == 0
            ? continuation(cancellationToken)
            : ValidateAsync(request, registered, continuation, cancellationToken);
    }

    private static async Task<TResponse> ValidateAsync(
        TRequest request,
        IValidator<TRequest>[] registered,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        List<ValidationFailure>? failures = null;
        foreach (var validator in registered)
        {
            // Sequential on purpose: validators may share scoped dependencies that are not thread-safe.
            var result = await validator.ValidateAsync(request, cancellationToken).ConfigureAwait(false);
            if (!result.IsValid)
            {
                (failures ??= []).AddRange(result.Errors);
            }
        }

        return failures is null
            ? await continuation(cancellationToken).ConfigureAwait(false)
            : ResultFailureFactory<TResponse>.Failure(ValidationBehaviorErrors.From(failures));
    }
}
