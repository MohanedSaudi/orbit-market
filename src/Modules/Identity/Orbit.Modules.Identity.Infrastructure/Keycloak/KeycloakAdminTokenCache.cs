namespace Orbit.Modules.Identity.Infrastructure.Keycloak;

internal sealed class KeycloakAdminTokenCache : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _accessToken;
    private DateTimeOffset _expiresAtUtc = DateTimeOffset.MinValue;

    public async Task<string?> GetOrAcquireAsync(
        TimeProvider timeProvider,
        TimeSpan safetyBuffer,
        Func<CancellationToken, Task<(string AccessToken, int ExpiresInSeconds)?>> acquireAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(acquireAsync);

        DateTimeOffset now = timeProvider.GetUtcNow();
        string? cached = _accessToken;
        if (!string.IsNullOrWhiteSpace(cached) && now.Add(safetyBuffer) < _expiresAtUtc)
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            now = timeProvider.GetUtcNow();
            if (!string.IsNullOrWhiteSpace(_accessToken) && now.Add(safetyBuffer) < _expiresAtUtc)
            {
                return _accessToken;
            }

            (string AccessToken, int ExpiresInSeconds)? acquired = await acquireAsync(cancellationToken)
                .ConfigureAwait(false);
            if (acquired is null || string.IsNullOrWhiteSpace(acquired.Value.AccessToken))
            {
                _accessToken = null;
                _expiresAtUtc = DateTimeOffset.MinValue;
                return null;
            }

            if (acquired.Value.ExpiresInSeconds > 0)
            {
                _accessToken = acquired.Value.AccessToken;
                _expiresAtUtc = timeProvider.GetUtcNow().AddSeconds(acquired.Value.ExpiresInSeconds);
            }
            else
            {
                _accessToken = null;
                _expiresAtUtc = DateTimeOffset.MinValue;
            }

            return acquired.Value.AccessToken;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task InvalidateAsync(string? staleToken, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (staleToken is null || string.Equals(_accessToken, staleToken, StringComparison.Ordinal))
            {
                _accessToken = null;
                _expiresAtUtc = DateTimeOffset.MinValue;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
