using Microsoft.EntityFrameworkCore;

using Npgsql;

using Orbit.BuildingBlocks.Application.Exceptions;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence;

public static class PersistenceErrors
{
    public static readonly Error ConcurrencyConflict = Error.Conflict(
        "Persistence.ConcurrencyConflict",
        "The resource was modified by another operation. Please retry.");

    public static readonly Error DuplicateRecord = Error.Conflict(
        "Persistence.DuplicateRecord",
        "A record with the same unique key already exists.");
}

/// <summary>Maps EF Core <c>xmin</c> concurrency exceptions and PostgreSQL unique violations to <see cref="ErrorType.Conflict"/>.</summary>
public sealed class ConcurrencyExceptionErrorMapper : IExceptionErrorMapper
{
    public Error? TryMap(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is DbUpdateConcurrencyException)
        {
            return PersistenceErrors.ConcurrencyConflict;
        }

        if (exception is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
            or PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            PersistenceTelemetry.ConcurrencyConflicts.Add(1, new KeyValuePair<string, object?>("orbit.db.error", "unique_violation"));
            return PersistenceErrors.DuplicateRecord;
        }

        return null;
    }
}
