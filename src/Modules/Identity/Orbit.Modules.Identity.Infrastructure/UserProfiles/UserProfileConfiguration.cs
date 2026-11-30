using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Infrastructure.UserProfiles;

internal sealed class UserProfileConfiguration : IEntityTypeConfiguration<UserProfile>
{
    public void Configure(EntityTypeBuilder<UserProfile> builder)
    {
        builder.ToTable("user_profiles");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => UserId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.KeycloakSubjectId)
            .HasColumnName("keycloak_subject_id")
            .HasMaxLength(128)
            .IsRequired();

        builder.Property(x => x.Email)
            .HasColumnName("email")
            .HasMaxLength(Email.MaxLength)
            .HasConversion(
                email => email == null ? null : email.Value,
                value => value == null ? null : Email.FromPersisted(value));

        builder.Property(x => x.PhoneNumber)
            .HasColumnName("phone_number")
            .HasMaxLength(PhoneNumber.MaxLength)
            .HasConversion(
                phone => phone == null ? null : phone.Value,
                value => value == null ? null : PhoneNumber.FromPersisted(value));

        builder.Property(x => x.DisplayName)
            .HasColumnName("display_name")
            .HasMaxLength(200);

        builder.Property(x => x.EmailVerified)
            .HasColumnName("email_verified")
            .IsRequired();

        builder.Property(x => x.EmailVerifiedAt)
            .HasColumnName("email_verified_at");

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.DeletionRequestedAt)
            .HasColumnName("deletion_requested_at");

        builder.Property(x => x.DeletionGraceEndsAt)
            .HasColumnName("deletion_grace_ends_at");

        builder.Property(x => x.AnonymizedAt)
            .HasColumnName("anonymized_at");

        builder.HasIndex(x => x.KeycloakSubjectId)
            .IsUnique()
            .HasDatabaseName("ux_user_profiles_keycloak_subject_id");

        builder.HasIndex(x => x.Email)
            .IsUnique()
            .HasDatabaseName("ux_user_profiles_email")
            .HasFilter("email IS NOT NULL");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_user_profiles_created_at_id");
    }
}
