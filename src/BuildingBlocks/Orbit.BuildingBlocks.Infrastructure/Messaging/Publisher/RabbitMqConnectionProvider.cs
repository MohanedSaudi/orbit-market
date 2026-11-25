using Microsoft.Extensions.Logging;

using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;

/// <summary>Manages a reusable long-lived RabbitMQ connection and creates per-operation async channels.</summary>
public interface IRabbitMqConnectionProvider : IAsyncDisposable
{
    ValueTask<IConnection> GetConnectionAsync(CancellationToken cancellationToken);

    ValueTask<IChannel> CreatePublishChannelAsync(CancellationToken cancellationToken);

    ValueTask<IChannel> CreateChannelAsync(CancellationToken cancellationToken);
}

/// <summary>Thread-safe RabbitMQ.Client v7 connection provider reusing a single long-lived connection.</summary>
public sealed class RabbitMqConnectionProvider : IRabbitMqConnectionProvider
{
    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqConnectionProvider> _logger;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private IConnection? _connection;
    private bool _disposed;

    public RabbitMqConnectionProvider(
        RabbitMqOptions options,
        ILogger<RabbitMqConnectionProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        options.Validate();

        _options = options;
        _logger = logger;
    }

    public async ValueTask<IConnection> GetConnectionAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        IConnection? existing = _connection;
        if (existing is { IsOpen: true })
        {
            return existing;
        }

        await _connectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync().ConfigureAwait(false);
                _connection = null;
            }

            var factory = new ConnectionFactory
            {
                Uri = new Uri(_options.ConnectionString),
                ClientProvidedName = _options.ClientProvidedName,
                RequestedConnectionTimeout = _options.ConnectionTimeout,
                AutomaticRecoveryEnabled = true,
                TopologyRecoveryEnabled = true
            };

            try
            {
                _connection = await factory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
                MessagingLog.ConnectionEstablished(_logger, _options.ClientProvidedName);
                return _connection;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is BrokerUnreachableException or AlreadyClosedException or IOException or TimeoutException)
            {
                throw new BrokerUnavailableException("Failed to establish RabbitMQ connection.", ex);
            }
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public async ValueTask<IChannel> CreatePublishChannelAsync(CancellationToken cancellationToken)
    {
        IConnection connection = await GetConnectionAsync(cancellationToken).ConfigureAwait(false);
        var channelOptions = new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true);

        try
        {
            return await connection.CreateChannelAsync(channelOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is AlreadyClosedException or BrokerUnreachableException or OperationInterruptedException or IOException)
        {
            throw new BrokerUnavailableException("Failed to create RabbitMQ publish channel with confirmations enabled.", ex);
        }
    }

    public async ValueTask<IChannel> CreateChannelAsync(CancellationToken cancellationToken)
    {
        IConnection connection = await GetConnectionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await connection.CreateChannelAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is AlreadyClosedException or BrokerUnreachableException or OperationInterruptedException or IOException)
        {
            throw new BrokerUnavailableException("Failed to create RabbitMQ channel.", ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await _connectionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_connection is not null)
            {
                await _connection.DisposeAsync().ConfigureAwait(false);
                _connection = null;
            }
        }
        finally
        {
            _connectionLock.Release();
            _connectionLock.Dispose();
        }
    }
}
