using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Transactions;

/// <summary>Transaction hook implemented per module by infrastructure (EF Core DbContext plus outbox).</summary>
public interface IUnitOfWork
{
    Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken);
}

/// <summary>Disposing without <see cref="CommitAsync"/> rolls the transaction back.</summary>
public interface IUnitOfWorkTransaction : IAsyncDisposable
{
    /// <summary>Saves changes, writes outbox messages and commits atomically.</summary>
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>Associates a request assembly with its module-scoped <see cref="IUnitOfWork"/> service type.</summary>
public sealed record ModuleUnitOfWorkRegistration(Assembly RequestAssembly, Type UnitOfWorkServiceType);

/// <summary>Resolves the module-scoped <see cref="IUnitOfWork"/> for a command request type.</summary>
public interface IUnitOfWorkResolver
{
    IUnitOfWork Resolve(Type requestType, IServiceProvider serviceProvider);
}

internal sealed class ModuleUnitOfWorkResolver : IUnitOfWorkResolver
{
    private readonly Dictionary<Assembly, Type> _byAssembly = [];

    public ModuleUnitOfWorkResolver(IEnumerable<ModuleUnitOfWorkRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);

        foreach (ModuleUnitOfWorkRegistration registration in registrations)
        {
            if (_byAssembly.TryGetValue(registration.RequestAssembly, out Type? existing))
            {
                if (existing != registration.UnitOfWorkServiceType)
                {
                    throw new InvalidOperationException(
                        $"Assembly '{registration.RequestAssembly.GetName().Name}' already registered unit of work '{existing.Name}'; "
                        + $"cannot also register '{registration.UnitOfWorkServiceType.Name}'.");
                }

                continue;
            }

            _byAssembly[registration.RequestAssembly] = registration.UnitOfWorkServiceType;
        }
    }

    public IUnitOfWork Resolve(Type requestType, IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(requestType);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        if (_byAssembly.TryGetValue(requestType.Assembly, out Type? unitOfWorkType))
        {
            return (IUnitOfWork)serviceProvider.GetRequiredService(unitOfWorkType);
        }

        return serviceProvider.GetRequiredService<IUnitOfWork>();
    }
}

public static class UnitOfWorkServiceCollectionExtensions
{
    /// <summary>
    /// Binds all commands declared in <typeparamref name="TRequestAssemblyMarker"/>'s assembly to
    /// <typeparamref name="TUnitOfWork"/> so multiple modules coexist without shadowing each other's <see cref="IUnitOfWork"/>.
    /// </summary>
    public static IServiceCollection AddModuleUnitOfWork<TRequestAssemblyMarker, TUnitOfWork>(
        this IServiceCollection services)
        where TUnitOfWork : class, IUnitOfWork
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IUnitOfWorkResolver, ModuleUnitOfWorkResolver>();
        services.AddSingleton(new ModuleUnitOfWorkRegistration(typeof(TRequestAssemblyMarker).Assembly, typeof(TUnitOfWork)));
        return services;
    }
}

/// <summary>Registers best-effort rollback callbacks executed when the active command's <see cref="IUnitOfWorkTransaction.CommitAsync"/> fails.</summary>
public interface IUnitOfWorkRollbackHooks
{
    void OnRollback(Func<CancellationToken, Task> compensation);
}

internal sealed class UnitOfWorkRollbackHooks : IUnitOfWorkRollbackHooks
{
    private readonly AsyncLocal<RollbackFrame?> _current = new();

    public void OnRollback(Func<CancellationToken, Task> compensation)
    {
        ArgumentNullException.ThrowIfNull(compensation);
        _current.Value?.Callbacks.Add(compensation);
    }

    internal RollbackFrame PushFrame() => _current.Value = new RollbackFrame(_current.Value);

    internal void DiscardFrame(RollbackFrame frame) => _current.Value = frame.Parent;

    internal async Task ExecuteAndPopAsync(RollbackFrame frame, CancellationToken cancellationToken)
    {
        _current.Value = frame.Parent;
        for (int i = frame.Callbacks.Count - 1; i >= 0; i--)
        {
            try
            {
                await frame.Callbacks[i](cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Best-effort compensation must never mask the commit fault or block remaining hooks.
            }
        }
    }

    internal sealed class RollbackFrame(RollbackFrame? parent)
    {
        public RollbackFrame? Parent { get; } = parent;
        public List<Func<CancellationToken, Task>> Callbacks { get; } = [];
    }
}

/// <summary>Wraps the command handler in a transaction and commits only successful results.</summary>
internal sealed class UnitOfWorkBehavior<TRequest, TResponse>(
    IServiceProvider serviceProvider,
    IUnitOfWorkResolver unitOfWorkResolver) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>, IBaseCommand
    where TResponse : Result
{
    public async Task<TResponse> HandleAsync(
        TRequest request,
        RequestHandlerContinuation<TResponse> continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        IUnitOfWork unitOfWork = unitOfWorkResolver.Resolve(typeof(TRequest), serviceProvider);
        UnitOfWorkRollbackHooks? rollbackHooks = serviceProvider.GetService<IUnitOfWorkRollbackHooks>() as UnitOfWorkRollbackHooks;
        IUnitOfWorkTransaction transaction = await unitOfWork.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            UnitOfWorkRollbackHooks.RollbackFrame? frame = rollbackHooks?.PushFrame();
            try
            {
                TResponse response = await continuation(cancellationToken).ConfigureAwait(false);
                if (response.IsSuccess)
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }

                if (rollbackHooks is not null && frame is not null)
                {
                    rollbackHooks.DiscardFrame(frame);
                }

                return response;
            }
            catch
            {
                if (rollbackHooks is not null && frame is not null)
                {
                    await rollbackHooks.ExecuteAndPopAsync(frame, CancellationToken.None).ConfigureAwait(false);
                }

                throw;
            }
        }
    }
}
