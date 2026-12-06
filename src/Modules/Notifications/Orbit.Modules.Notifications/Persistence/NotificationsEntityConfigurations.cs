using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Orbit.Modules.Notifications.Persistence;

internal sealed class NotificationRequestConfiguration : IEntityTypeConfiguration<NotificationRequest>
{
    public void Configure(EntityTypeBuilder<NotificationRequest> builder)
    {
        builder.ToTable("notification_requests");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => NotificationRequestId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.SourceEventId).HasColumnName("source_event_id").IsRequired();
        builder.Property(x => x.Channel).HasColumnName("channel").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.RecipientUserId).HasColumnName("recipient_user_id").IsRequired();
        builder.Property(x => x.RecipientAddress).HasColumnName("recipient_address").HasMaxLength(320).IsRequired();
        builder.Property(x => x.Locale).HasColumnName("locale").HasMaxLength(8).IsRequired();
        builder.Property(x => x.TemplateKey).HasColumnName("template_key").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Subject).HasColumnName("subject").HasMaxLength(256).IsRequired();
        builder.Property(x => x.Body).HasColumnName("body").HasColumnType("text").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.AttemptCount).HasColumnName("attempt_count").IsRequired();
        builder.Property(x => x.MaxAttempts).HasColumnName("max_attempts").IsRequired();
        builder.Property(x => x.NextRetryAtUtc).HasColumnName("next_retry_at_utc");
        builder.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(2000);
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        builder.Property(x => x.SentAtUtc).HasColumnName("sent_at_utc");

        builder.HasIndex(x => new { x.SourceEventId, x.Channel })
            .IsUnique()
            .HasDatabaseName("ux_notification_requests_source_event_channel");

        builder.HasIndex(x => new { x.Status, x.NextRetryAtUtc })
            .HasDatabaseName("ix_notification_requests_retry_due");

        builder.HasIndex(x => new { x.RecipientUserId, x.Channel, x.CreatedAtUtc, x.Id })
            .HasDatabaseName("ix_notification_requests_recipient_inbox");
    }
}

internal sealed class TemplateConfiguration : IEntityTypeConfiguration<Template>
{
    public void Configure(EntityTypeBuilder<Template> builder)
    {
        builder.ToTable("templates");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => TemplateId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.Key).HasColumnName("key").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Locale).HasColumnName("locale").HasMaxLength(8).IsRequired();
        builder.Property(x => x.SubjectTemplate).HasColumnName("subject_template").HasMaxLength(256).IsRequired();
        builder.Property(x => x.BodyTemplate).HasColumnName("body_template").HasColumnType("text").IsRequired();
        builder.Property(x => x.IsActive).HasColumnName("is_active").IsRequired();
        builder.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

        builder.HasIndex(x => new { x.Key, x.Locale })
            .IsUnique()
            .HasDatabaseName("ux_templates_key_locale");
    }
}

internal sealed class PreferenceConfiguration : IEntityTypeConfiguration<Preference>
{
    public void Configure(EntityTypeBuilder<Preference> builder)
    {
        builder.ToTable("preferences");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => PreferenceId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(x => x.EmailEnabled).HasColumnName("email_enabled").IsRequired();
        builder.Property(x => x.InAppEnabled).HasColumnName("in_app_enabled").IsRequired();
        builder.Property(x => x.PreferredLocale).HasColumnName("preferred_locale").HasMaxLength(8).IsRequired();
        builder.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

        builder.HasIndex(x => x.UserId)
            .IsUnique()
            .HasDatabaseName("ux_preferences_user_id");
    }
}
