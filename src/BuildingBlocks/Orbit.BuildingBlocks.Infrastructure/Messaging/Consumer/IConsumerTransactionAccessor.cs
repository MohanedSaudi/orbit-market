using System.Data.Common;

using Dapper;

using Orbit.BuildingBlocks.Infrastructure.Persistence;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;

/// <summary>
/// Scoped, non-owning Dapper command executor enlisted in the consumer host's single PostgreSQL transaction.
/// Deliberately does NOT expose raw <see cref="DbConnection"/> or <see cref="DbTransaction"/> instances so
/// handlers cannot commit, roll back, dispose, or open competing transactions.
/// </summary>
public interface IConsumerTransactionAccessor
{
    bool HasActiveTransaction { get; }

    string Schema { get; }

    Task<int> ExecuteAsync(
        string sql,
        object? param = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<T>> QueryAsync<T>(
        string sql,
        object? param = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default);

    Task<T> QuerySingleAsync<T>(
        string sql,
        object? param = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default);

    Task<T?> QuerySingleOrDefaultAsync<T>(
        string sql,
        object? param = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default);

    Task<T?> ExecuteScalarAsync<T>(
        string sql,
        object? param = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default);
}

internal sealed class ConsumerTransactionAccessor : IConsumerTransactionAccessor
{
    private DbConnection? _connection;
    private DbTransaction? _transaction;
    private string? _schema;
    private int _defaultCommandTimeoutSeconds = 15;

    public bool HasActiveTransaction => _connection is not null && _transaction is not null && _schema is not null;

    public string Schema =>
        _schema ?? throw new InvalidOperationException("No active consumer database transaction is attached to the current delivery scope.");

    public void Attach(
        DbConnection connection,
        DbTransaction transaction,
        string schema,
        int defaultCommandTimeoutSeconds)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        if (HasActiveTransaction)
        {
            throw new InvalidOperationException("A consumer transaction is already attached to this delivery scope.");
        }

        _connection = connection;
        _transaction = transaction;
        _schema = schema;
        _defaultCommandTimeoutSeconds = Math.Max(1, defaultCommandTimeoutSeconds);
    }

    public void Detach()
    {
        _connection = null;
        _transaction = null;
        _schema = null;
    }

    public Task<int> ExecuteAsync(
        string sql,
        object? param = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        (DbConnection connection, DbTransaction transaction) = GetActiveState();
        return connection.ExecuteAsync(new CommandDefinition(
            sql,
            param,
            transaction: transaction,
            commandTimeout: commandTimeout ?? _defaultCommandTimeoutSeconds,
            cancellationToken: cancellationToken));
    }

    public Task<IEnumerable<T>> QueryAsync<T>(
        string sql,
        object? param = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        (DbConnection connection, DbTransaction transaction) = GetActiveState();
        return connection.QueryAsync<T>(new CommandDefinition(
            sql,
            param,
            transaction: transaction,
            commandTimeout: commandTimeout ?? _defaultCommandTimeoutSeconds,
            cancellationToken: cancellationToken));
    }

    public Task<T> QuerySingleAsync<T>(
        string sql,
        object? param = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        (DbConnection connection, DbTransaction transaction) = GetActiveState();
        return connection.QuerySingleAsync<T>(new CommandDefinition(
            sql,
            param,
            transaction: transaction,
            commandTimeout: commandTimeout ?? _defaultCommandTimeoutSeconds,
            cancellationToken: cancellationToken));
    }

    public Task<T?> QuerySingleOrDefaultAsync<T>(
        string sql,
        object? param = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        (DbConnection connection, DbTransaction transaction) = GetActiveState();
        return connection.QuerySingleOrDefaultAsync<T>(new CommandDefinition(
            sql,
            param,
            transaction: transaction,
            commandTimeout: commandTimeout ?? _defaultCommandTimeoutSeconds,
            cancellationToken: cancellationToken));
    }

    public Task<T?> ExecuteScalarAsync<T>(
        string sql,
        object? param = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        (DbConnection connection, DbTransaction transaction) = GetActiveState();
        return connection.ExecuteScalarAsync<T>(new CommandDefinition(
            sql,
            param,
            transaction: transaction,
            commandTimeout: commandTimeout ?? _defaultCommandTimeoutSeconds,
            cancellationToken: cancellationToken));
    }

    private (DbConnection Connection, DbTransaction Transaction) GetActiveState()
    {
        DbConnection? conn = _connection;
        DbTransaction? tx = _transaction;
        if (conn is null || tx is null)
        {
            throw new InvalidOperationException("No active consumer database transaction is attached to the current delivery scope.");
        }

        return (conn, tx);
    }
}

/// <summary>
/// Scoped <see cref="IOutboxContext"/> populated per message delivery so cascading domain events saved through
/// <see cref="ModuleDbContextBase.SaveChangesAsync"/> automatically inherit <see cref="CorrelationId"/>,
/// <see cref="CausationId"/> (the incoming event id), and W3C <see cref="TraceParent"/>.
/// </summary>
internal sealed class ConsumerOutboxContext : IOutboxContext
{
    public string? CorrelationId { get; private set; }

    public string? CausationId { get; private set; }

    public string? TraceParent { get; private set; }

    public void Set(string? correlationId, string? causationId, string? traceParent)
    {
        CorrelationId = correlationId;
        CausationId = causationId;
        TraceParent = traceParent;
    }

    public void Clear()
    {
        CorrelationId = null;
        CausationId = null;
        TraceParent = null;
    }
}
