using System.Collections.Concurrent;
using System.Globalization;

using Microsoft.Extensions.Options;

using Orbit.Bff.Security;

using StackExchange.Redis;

namespace Orbit.Bff.Impersonation;

internal interface IImpersonationAuditStream
{
    Task AppendAsync(ImpersonationAuditEntry entry, CancellationToken cancellationToken);
}

internal sealed class RedisImpersonationAuditStream(
    IConnectionMultiplexer multiplexer,
    IOptions<BffOptions> bffOptions) : IImpersonationAuditStream
{
    private readonly string _streamKey = bffOptions.Value.Impersonation.AuditStreamKey;

    public async Task AppendAsync(ImpersonationAuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();

        IDatabase db = multiplexer.GetDatabase();
        NameValueEntry[] fields =
        [
            new("event_id", entry.EventId.ToString("D")),
            new("event_type", entry.EventType),
            new("impersonation_id", entry.ImpersonationId.ToString("D")),
            new("actor_id", entry.ActorId),
            new("subject_id", entry.SubjectId),
            new("http_method", entry.Method),
            new("path", entry.Path),
            new("status_code", entry.StatusCode.ToString(CultureInfo.InvariantCulture)),
            new("outcome", entry.Outcome),
            new("detail", entry.Detail ?? string.Empty),
            new("occurred_at", entry.OccurredAt.ToString("O", CultureInfo.InvariantCulture)),
            new("trace_id", entry.TraceId ?? string.Empty),
        ];

        await db.StreamAddAsync(_streamKey, fields).ConfigureAwait(false);
    }
}

internal sealed class InMemoryImpersonationAuditStream : IImpersonationAuditStream
{
    private readonly ConcurrentQueue<ImpersonationAuditEntry> _entries = new();

    public IReadOnlyList<ImpersonationAuditEntry> Entries => [.. _entries];

    public Task AppendAsync(ImpersonationAuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();
        _entries.Enqueue(entry);
        return Task.CompletedTask;
    }
}
