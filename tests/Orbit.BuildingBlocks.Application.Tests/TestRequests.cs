using System.Collections.Concurrent;
using System.Data;
using System.Runtime.CompilerServices;

using FluentValidation;

using Orbit.BuildingBlocks.Application.Authorization;
using Orbit.BuildingBlocks.Application.Caching;
using Orbit.BuildingBlocks.Application.Exceptions;
using Orbit.BuildingBlocks.Application.Idempotency;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Transactions;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Tests;

// Requests ------------------------------------------------------------------------------------

internal sealed record CreateWidget(string Name, int Quantity, string IdempotencyKey) : ICommand<Guid>, IIdempotentCommand;

internal sealed record ArchiveWidget(Guid Id) : ICommand;

internal sealed record GetWidget(int Id) : IQuery<string>, ICacheableQuery
{
    public string CacheKey => $"widget:{Id}";

    public TimeSpan? Expiration => TimeSpan.FromMinutes(5);
}

internal sealed record OrphanQuery : IQuery<int>;

internal sealed record StreamWidgets(int Count) : IStreamQuery<int>;

internal sealed record WidgetCreated(string Name) : INotification;

internal sealed record NobodyListens : INotification;

internal sealed record FaultyNotification : INotification;

internal static class Widgets
{
    public static readonly Guid Id = Guid.Parse("0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b");

    public static CreateWidget Valid(string name = "widget", string key = "key-1") => new(name, 2, key);
}

// Handlers ------------------------------------------------------------------------------------

internal sealed class CreateWidgetHandler(InvocationLog log) : ICommandHandler<CreateWidget, Guid>
{
    public Task<Result<Guid>> HandleAsync(CreateWidget command, CancellationToken cancellationToken)
    {
        log.Add("Handler");
        cancellationToken.ThrowIfCancellationRequested();
        return command.Name switch
        {
            "boom" => throw new InvalidOperationException("kaboom"),
            "race" => throw new DBConcurrencyException("row changed"),
            "missing" => Task.FromResult(Result.Failure<Guid>(Error.NotFound("Widget.NotFound", "Widget was not found."))),
            _ => Task.FromResult(Result.Success(Widgets.Id))
        };
    }
}

internal sealed class ArchiveWidgetHandler(InvocationLog log) : ICommandHandler<ArchiveWidget>
{
    public Task<Result> HandleAsync(ArchiveWidget command, CancellationToken cancellationToken)
    {
        log.Add("Handler");
        return Task.FromResult(Result.Success());
    }
}

internal sealed class GetWidgetHandler(InvocationLog log) : IQueryHandler<GetWidget, string>
{
    public Task<Result<string>> HandleAsync(GetWidget query, CancellationToken cancellationToken)
    {
        log.Add("Handler");
        return Task.FromResult(query.Id == 404
            ? Result.Failure<string>(Error.NotFound("Widget.NotFound", "Widget was not found."))
            : Result.Success($"widget-{query.Id}"));
    }
}

internal sealed class StreamWidgetsHandler : IStreamQueryHandler<StreamWidgets, int>
{
    public Task<Result<IAsyncEnumerable<int>>> HandleAsync(StreamWidgets query, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(Generate(query.Count, cancellationToken)));

    private static async IAsyncEnumerable<int> Generate(int count, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var i = 1; i <= count; i++)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return i;
        }
    }
}

// Notification handlers are declared in the order they are expected to run.
internal sealed class WidgetCreatedAuditHandler(InvocationLog log) : INotificationHandler<WidgetCreated>
{
    public async Task HandleAsync(WidgetCreated notification, CancellationToken cancellationToken)
    {
        await Task.Yield();
        log.Add($"Audit:{notification.Name}");
        log.AddToken(cancellationToken);
    }
}

internal sealed class WidgetCreatedEmailHandler(InvocationLog log) : INotificationHandler<WidgetCreated>
{
    public Task HandleAsync(WidgetCreated notification, CancellationToken cancellationToken)
    {
        log.Add($"Email:{notification.Name}");
        log.AddToken(cancellationToken);
        return Task.CompletedTask;
    }
}

internal sealed class FaultyNotificationThrowingHandler(InvocationLog log) : INotificationHandler<FaultyNotification>
{
    public Task HandleAsync(FaultyNotification notification, CancellationToken cancellationToken)
    {
        log.Add("Throwing");
        throw new InvalidOperationException("handler failed");
    }
}

internal sealed class FaultyNotificationSecondHandler(InvocationLog log) : INotificationHandler<FaultyNotification>
{
    public Task HandleAsync(FaultyNotification notification, CancellationToken cancellationToken)
    {
        log.Add("Second");
        return Task.CompletedTask;
    }
}

// Authorizers and validators (discovered by assembly scanning) ----------------------------------

internal sealed class CreateWidgetAuthorizer(InvocationLog log) : IRequestAuthorizer<CreateWidget>
{
    public Task<Result> AuthorizeAsync(CreateWidget request, CancellationToken cancellationToken)
    {
        log.Add("Authorization");
        return Task.FromResult(request.Name == "deny"
            ? Result.Failure(Error.Forbidden("Widget.Forbidden", "Caller cannot create widgets in this store."))
            : Result.Success());
    }
}

internal sealed class GetWidgetAuthorizer(InvocationLog log) : IRequestAuthorizer<GetWidget>
{
    public Task<Result> AuthorizeAsync(GetWidget request, CancellationToken cancellationToken)
    {
        log.Add("Authorization");
        return Task.FromResult(request.Id < 0
            ? Result.Failure(Error.Unauthorized("Widget.Unauthorized", "Sign in first."))
            : Result.Success());
    }
}

internal sealed class CreateWidgetValidator : AbstractValidator<CreateWidget>
{
    public CreateWidgetValidator(InvocationLog log)
    {
        RuleFor(x => x.IdempotencyKey).Custom((_, _) => log.Add("Validation"));
        RuleFor(x => x.Name).NotEmpty().WithErrorCode("Widget.NameRequired");
        RuleFor(x => x.Quantity).GreaterThan(0).WithErrorCode("Widget.QuantityPositive");
    }
}

internal sealed class CreateWidgetReservedNameValidator : AbstractValidator<CreateWidget>
{
    public CreateWidgetReservedNameValidator() =>
        RuleFor(x => x.Name).NotEqual("reserved").WithErrorCode("Widget.NameReserved");
}

internal sealed class GetWidgetValidator : AbstractValidator<GetWidget>
{
    public GetWidgetValidator(InvocationLog log)
    {
        RuleFor(x => x.Id).Custom((_, _) => log.Add("Validation"));
        RuleFor(x => x.Id).NotEqual(0).WithErrorCode("Widget.IdRequired");
    }
}

// Infrastructure fakes ------------------------------------------------------------------------

internal sealed class FakeUnitOfWork(InvocationLog log) : IUnitOfWork
{
    private int _commits;

    public int Commits => Volatile.Read(ref _commits);

    public bool FailOnCommit { get; set; }

    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        log.Add("Transaction");
        return Task.FromResult<IUnitOfWorkTransaction>(new Transaction(this, log));
    }

    private sealed class Transaction(FakeUnitOfWork owner, InvocationLog log) : IUnitOfWorkTransaction
    {
        private bool _committed;

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            if (owner.FailOnCommit)
            {
                throw new InvalidOperationException("commit failed");
            }

            _committed = true;
            Interlocked.Increment(ref owner._commits);
            log.Add("Commit");
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            if (!_committed)
            {
                log.Add("Rollback");
            }

            return ValueTask.CompletedTask;
        }
    }
}

internal sealed class FakeIdempotencyStore(InvocationLog log) : IIdempotencyStore
{
    private readonly ConcurrentDictionary<string, Result> _completed = new();

    public Task<IdempotencyEntry<TResponse>> TryBeginAsync<TResponse>(IIdempotentCommand command, CancellationToken cancellationToken)
        where TResponse : Result
    {
        log.Add("Idempotency");
        if (command.IdempotencyKey == "in-progress")
        {
            return Task.FromResult(new IdempotencyEntry<TResponse>(
                IdempotencyStatus.Rejected,
                Error: Error.Conflict("Idempotency.InProgress", "A request with this key is in progress.")));
        }

        return Task.FromResult(_completed.TryGetValue(command.IdempotencyKey, out var stored)
            ? new IdempotencyEntry<TResponse>(IdempotencyStatus.Completed, (TResponse)stored)
            : new IdempotencyEntry<TResponse>(IdempotencyStatus.Started));
    }

    public Task CompleteAsync<TResponse>(IIdempotentCommand command, TResponse response, CancellationToken cancellationToken)
        where TResponse : Result
    {
        log.Add("IdempotencyComplete");
        _completed[command.IdempotencyKey] = response;
        return Task.CompletedTask;
    }

    public Task ReleaseAsync(IIdempotentCommand command, CancellationToken cancellationToken)
    {
        log.Add("IdempotencyRelease");
        return Task.CompletedTask;
    }
}

internal sealed class FakeQueryCache(InvocationLog log) : IQueryCache
{
    private readonly ConcurrentDictionary<string, Result> _items = new();

    public Task<TResponse?> GetAsync<TResponse>(string key, CancellationToken cancellationToken)
        where TResponse : Result
    {
        log.Add("Caching");
        return Task.FromResult(_items.TryGetValue(key, out var cached) ? (TResponse)cached : null);
    }

    public Task SetAsync<TResponse>(string key, TResponse response, TimeSpan? expiration, CancellationToken cancellationToken)
        where TResponse : Result
    {
        log.Add("CacheSet");
        _items[key] = response;
        return Task.CompletedTask;
    }
}

internal sealed class ConcurrencyExceptionMapper : IExceptionErrorMapper
{
    public Error? TryMap(Exception exception) =>
        exception is DBConcurrencyException
            ? Error.Conflict("General.Concurrency", "The resource was changed by another request.")
            : null;
}

internal sealed class RecordingBehavior<TRequest, TResponse>(InvocationLog log) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    public Task<TResponse> HandleAsync(TRequest request, RequestHandlerContinuation<TResponse> continuation, CancellationToken cancellationToken)
    {
        log.Add("Custom");
        return continuation(cancellationToken);
    }
}
