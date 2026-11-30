using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Infrastructure.Security;

internal sealed class SecurityIncidentConfiguration : IEntityTypeConfiguration<SecurityIncident>
{
    public void Configure(EntityTypeBuilder<SecurityIncident> builder)
    {
        builder.ToTable("security_incidents");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => SecurityIncidentId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.UserId)
            .HasColumnName("user_id")
            .HasConversion(id => id.Value, value => UserId.From(value))
            .IsRequired();

        builder.Property(x => x.SessionId)
            .HasColumnName("session_id")
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value,
                value => value.HasValue ? UserSessionId.From(value.Value) : null);

        builder.Property(x => x.Severity)
            .HasColumnName("severity")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.ComplexProperty(x => x.Event, eventBuilder =>
        {
            eventBuilder.Property(e => e.EventType)
                .HasColumnName("event_type")
                .HasMaxLength(64)
                .IsRequired();

            eventBuilder.Property(e => e.Summary)
                .HasColumnName("event_summary")
                .HasMaxLength(500)
                .IsRequired();

            eventBuilder.Property(e => e.IpAddress)
                .HasColumnName("event_ip_address")
                .HasMaxLength(64);

            eventBuilder.Property(e => e.UserAgent)
                .HasColumnName("event_user_agent")
                .HasMaxLength(512);

            eventBuilder.Property(e => e.OccurredAt)
                .HasColumnName("event_occurred_at")
                .IsRequired();
        });

        builder.Property(x => x.OccurredAt)
            .HasColumnName("occurred_at")
            .IsRequired();

        builder.Ignore(x => x.IsResolved);

        builder.Property(x => x.ResolvedAt)
            .HasColumnName("resolved_at");

        builder.Property(x => x.ResolutionNote)
            .HasColumnName("resolution_note")
            .HasMaxLength(1000);

        builder.HasIndex(x => new { x.UserId, x.OccurredAt })
            .HasDatabaseName("ix_security_incidents_user_id_occurred_at");

        builder.HasIndex(x => new { x.OccurredAt, x.Id })
            .HasDatabaseName("ix_security_incidents_occurred_at_id");
    }
}
