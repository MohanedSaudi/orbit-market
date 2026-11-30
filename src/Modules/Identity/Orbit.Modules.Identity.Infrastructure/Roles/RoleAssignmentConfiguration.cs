using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Infrastructure.Roles;

internal sealed class RoleAssignmentConfiguration : IEntityTypeConfiguration<RoleAssignment>
{
    public void Configure(EntityTypeBuilder<RoleAssignment> builder)
    {
        builder.ToTable("role_assignments");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => RoleAssignmentId.From(value))
            .ValueGeneratedNever();

        builder.Property(x => x.UserId)
            .HasColumnName("user_id")
            .HasConversion(id => id.Value, value => UserId.From(value))
            .IsRequired();

        builder.Ignore(x => x.Roles);

        builder.Property<List<RoleName>>("_roles")
            .HasColumnName("roles")
            .HasColumnType("text[]")
            .HasConversion(
                roles => roles.Select(r => r.Value).ToArray(),
                values => values.Select(RoleName.FromPersisted).ToList())
            .IsRequired()
            .Metadata.SetValueComparer(new ValueComparer<List<RoleName>>(
                (left, right) => left != null && right != null && left.SequenceEqual(right),
                list => list.Aggregate(0, (hash, item) => HashCode.Combine(hash, item.GetHashCode())),
                list => list.ToList()));

        builder.Property(x => x.IsSuspended)
            .HasColumnName("is_suspended")
            .IsRequired();

        builder.Property(x => x.SuspendedAt)
            .HasColumnName("suspended_at");

        builder.Property(x => x.SuspensionReason)
            .HasColumnName("suspension_reason")
            .HasMaxLength(500);

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .IsRequired();

        builder.HasIndex(x => x.UserId)
            .IsUnique()
            .HasDatabaseName("ux_role_assignments_user_id");

        builder.HasIndex(x => new { x.CreatedAt, x.Id })
            .HasDatabaseName("ix_role_assignments_created_at_id");
    }
}
