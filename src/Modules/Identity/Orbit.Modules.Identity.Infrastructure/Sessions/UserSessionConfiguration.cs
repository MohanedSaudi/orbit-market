using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Infrastructure.Sessions;

internal sealed class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> builder)
    {
        builder.ToTable("user_sessions");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => UserSessionId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.UserId)
            .HasColumnName("user_id")
            .HasConversion(id => id.Value, value => UserId.From(value))
            .IsRequired();

        builder.Property(x => x.KeycloakSessionId)
            .HasColumnName("keycloak_session_id")
            .HasMaxLength(128)
            .IsRequired();

        builder.Property(x => x.CurrentRefreshTokenHash)
            .HasColumnName("current_refresh_token_hash")
            .HasMaxLength(256)
            .IsRequired();

        builder.Ignore(x => x.RotatedRefreshTokenHashes);

        builder.Property<List<string>>("_rotatedRefreshTokenHashes")
            .HasColumnName("rotated_refresh_token_hashes")
            .HasColumnType("text[]")
            .IsRequired()
            .Metadata.SetValueComparer(new ValueComparer<List<string>>(
                (left, right) => left != null && right != null && left.SequenceEqual(right, StringComparer.Ordinal),
                list => list.Aggregate(0, (hash, item) => HashCode.Combine(hash, StringComparer.Ordinal.GetHashCode(item))),
                list => list.ToList()));

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.RotationCount)
            .HasColumnName("rotation_count")
            .IsRequired();

        builder.Property(x => x.DeviceInfo)
            .HasColumnName("device_info")
            .HasMaxLength(256);

        builder.Property(x => x.IpAddress)
            .HasColumnName("ip_address")
            .HasMaxLength(64);

        builder.Property(x => x.StartedAt)
            .HasColumnName("started_at")
            .IsRequired();

        builder.Property(x => x.LastRotatedAt)
            .HasColumnName("last_rotated_at");

        builder.Property(x => x.ExpiresAt)
            .HasColumnName("expires_at")
            .IsRequired();

        builder.Property(x => x.RevokedAt)
            .HasColumnName("revoked_at");

        builder.Property(x => x.RevocationReason)
            .HasColumnName("revocation_reason")
            .HasMaxLength(256);

        builder.HasIndex(x => x.KeycloakSessionId)
            .IsUnique()
            .HasDatabaseName("ux_user_sessions_keycloak_session_id");

        builder.HasIndex(x => new { x.UserId, x.Status })
            .HasDatabaseName("ix_user_sessions_user_id_status");

        builder.HasIndex(x => new { x.StartedAt, x.Id })
            .HasDatabaseName("ix_user_sessions_started_at_id");
    }
}
