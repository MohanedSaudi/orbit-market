using System.Data.Common;

using Npgsql;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence;

/// <summary>Opens pooled PostgreSQL connections for Dapper read queries (and optional write queries).</summary>
public interface IDbConnectionFactory
{
    ValueTask<DbConnection> OpenReadConnectionAsync(CancellationToken cancellationToken);

    ValueTask<DbConnection> OpenWriteConnectionAsync(CancellationToken cancellationToken);
}

/// <summary><see cref="IDbConnectionFactory"/> backed by Npgsql <see cref="NpgsqlDataSource"/> read/write pools.</summary>
public sealed class NpgsqlConnectionFactory : IDbConnectionFactory, IAsyncDisposable, IDisposable
{
    private readonly NpgsqlDataSource _writeDataSource;
    private readonly NpgsqlDataSource _readDataSource;
    private readonly bool _ownsReadDataSource;
    private readonly bool _ownsDataSources;

    public NpgsqlConnectionFactory(
        NpgsqlDataSource writeDataSource,
        NpgsqlDataSource? readDataSource = null,
        bool ownsDataSources = false)
    {
        ArgumentNullException.ThrowIfNull(writeDataSource);
        _writeDataSource = writeDataSource;
        _readDataSource = readDataSource ?? writeDataSource;
        _ownsReadDataSource = readDataSource is not null && !ReferenceEquals(readDataSource, writeDataSource);
        _ownsDataSources = ownsDataSources;
    }

    public async ValueTask<DbConnection> OpenReadConnectionAsync(CancellationToken cancellationToken) =>
        await _readDataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

    public async ValueTask<DbConnection> OpenWriteConnectionAsync(CancellationToken cancellationToken) =>
        await _writeDataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

    public void Dispose()
    {
        if (!_ownsDataSources)
        {
            return;
        }

        _writeDataSource.Dispose();
        if (_ownsReadDataSource)
        {
            _readDataSource.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_ownsDataSources)
        {
            return;
        }

        await _writeDataSource.DisposeAsync().ConfigureAwait(false);
        if (_ownsReadDataSource)
        {
            await _readDataSource.DisposeAsync().ConfigureAwait(false);
        }
    }
}
