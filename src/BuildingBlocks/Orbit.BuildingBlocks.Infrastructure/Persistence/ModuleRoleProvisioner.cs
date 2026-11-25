using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;

using Npgsql;

namespace Orbit.BuildingBlocks.Infrastructure.Persistence;

/// <summary>Definition of a module's isolated PostgreSQL schema and least-privilege role.</summary>
public sealed record ModuleDatabaseProvisioningSpec(
    string Schema,
    string RoleName,
    string Password,
    bool GrantCreateOnSchema = false);

/// <summary>
/// Provisions per-module PostgreSQL schemas and least-privilege <c>LOGIN</c> roles so database permissions
/// enforce ADR-002 schema boundaries.
/// </summary>
public static partial class ModuleRoleProvisioner
{
    private const string SetConfigSql = """
        SELECT
            set_config('orbit.p_schema', @schema, true),
            set_config('orbit.p_role', @role, true),
            set_config('orbit.p_password', @password, true),
            set_config('orbit.p_grant_create', @grant_create, true);
        """;

    private const string ProvisionBlockSql = """
        DO $$
        DECLARE
            v_schema text := current_setting('orbit.p_schema');
            v_role text := current_setting('orbit.p_role');
            v_password text := current_setting('orbit.p_password');
            v_grant_create boolean := current_setting('orbit.p_grant_create')::boolean;
        BEGIN
            EXECUTE format('CREATE SCHEMA IF NOT EXISTS %I', v_schema);

            IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = v_role) THEN
                EXECUTE format(
                    'CREATE ROLE %I LOGIN PASSWORD %L NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION',
                    v_role,
                    v_password);
            ELSE
                EXECUTE format(
                    'ALTER ROLE %I WITH LOGIN PASSWORD %L NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION',
                    v_role,
                    v_password);
            END IF;

            EXECUTE format('REVOKE ALL ON SCHEMA %I FROM PUBLIC', v_schema);
            EXECUTE format('REVOKE ALL ON ALL TABLES IN SCHEMA %I FROM PUBLIC', v_schema);
            EXECUTE format('REVOKE ALL ON ALL SEQUENCES IN SCHEMA %I FROM PUBLIC', v_schema);
            EXECUTE format('REVOKE ALL ON SCHEMA public FROM %I', v_role);
            EXECUTE format('ALTER DEFAULT PRIVILEGES IN SCHEMA %I REVOKE ALL ON TABLES FROM PUBLIC', v_schema);
            EXECUTE format('ALTER DEFAULT PRIVILEGES IN SCHEMA %I REVOKE ALL ON SEQUENCES FROM PUBLIC', v_schema);

            IF v_grant_create THEN
                EXECUTE format('GRANT USAGE, CREATE ON SCHEMA %I TO %I', v_schema, v_role);
            ELSE
                EXECUTE format('GRANT USAGE ON SCHEMA %I TO %I', v_schema, v_role);
                EXECUTE format('REVOKE CREATE ON SCHEMA %I FROM %I', v_schema, v_role);
            END IF;

            EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA %I TO %I', v_schema, v_role);
            EXECUTE format('GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA %I TO %I', v_schema, v_role);
            EXECUTE format('ALTER DEFAULT PRIVILEGES IN SCHEMA %I GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO %I', v_schema, v_role);
            EXECUTE format('ALTER DEFAULT PRIVILEGES IN SCHEMA %I GRANT USAGE, SELECT ON SEQUENCES TO %I', v_schema, v_role);
            EXECUTE format('ALTER ROLE %I SET search_path TO %I', v_role, v_schema);
        END
        $$;
        """;

    public static async Task ProvisionAsync(
        NpgsqlConnection adminConnection,
        ModuleDatabaseProvisioningSpec spec,
        CancellationToken cancellationToken,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(adminConnection);
        ArgumentNullException.ThrowIfNull(spec);
        ValidateIdentifier(spec.Schema, nameof(spec.Schema));
        ValidateIdentifier(spec.RoleName, nameof(spec.RoleName));
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Password);

        using var activity = PersistenceTelemetry.ActivitySource.StartActivity("persistence.provision_module_role");
        activity?.SetTag("orbit.db.schema", spec.Schema);
        activity?.SetTag("orbit.db.role", spec.RoleName);

        await using var transaction = await adminConnection
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        await using (var configCommand = new NpgsqlCommand(SetConfigSql, adminConnection, transaction))
        {
            configCommand.Parameters.AddWithValue("schema", spec.Schema);
            configCommand.Parameters.AddWithValue("role", spec.RoleName);
            configCommand.Parameters.AddWithValue("password", spec.Password);
            configCommand.Parameters.AddWithValue("grant_create", spec.GrantCreateOnSchema ? "true" : "false");
            await configCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var provisionCommand = new NpgsqlCommand(ProvisionBlockSql, adminConnection, transaction))
        {
            await provisionCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        if (logger is not null)
        {
            PersistenceLog.ModuleRoleProvisioned(logger, spec.Schema, spec.RoleName);
        }
    }

    /// <summary>Validates that a PostgreSQL identifier is lowercase snake_case within PostgreSQL's 63-byte limit.</summary>
    public static void ValidateIdentifier(string identifier, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(identifier) || !IdentifierRegex().IsMatch(identifier))
        {
            throw new ArgumentException(
                $"PostgreSQL identifier '{identifier}' must match ^[a-z][a-z0-9_]{{0,62}}$.",
                parameterName);
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierRegex();
}
