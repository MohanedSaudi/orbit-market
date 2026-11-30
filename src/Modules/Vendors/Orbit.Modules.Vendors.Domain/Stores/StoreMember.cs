using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Stores;

internal enum StoreMemberRole
{
    Owner = 0,
    Staff = 1
}

internal enum StoreMemberStatus
{
    Invited = 0,
    Active = 1
}

/// <summary>
/// Store membership entity always owned by and scoped to a single <see cref="Store"/> aggregate.
/// </summary>
internal sealed class StoreMember : Entity<StoreMemberId>
{
    public const int MaxEmailLength = 254;

    private StoreMember()
    {
        StoreId = null!;
        Email = string.Empty;
    }

    private StoreMember(
        StoreMemberId id,
        StoreId storeId,
        Guid? userId,
        string email,
        StoreMemberRole role,
        StoreMemberStatus status,
        DateTimeOffset invitedAt,
        DateTimeOffset? acceptedAt)
        : base(id)
    {
        StoreId = storeId;
        UserId = userId;
        Email = email;
        Role = role;
        Status = status;
        InvitedAt = invitedAt;
        AcceptedAt = acceptedAt;
    }

    public StoreId StoreId { get; private set; }

    public Guid? UserId { get; private set; }

    public string Email { get; private set; }

    public StoreMemberRole Role { get; private set; }

    public StoreMemberStatus Status { get; private set; }

    public DateTimeOffset InvitedAt { get; private set; }

    public DateTimeOffset? AcceptedAt { get; private set; }

    internal static StoreMember CreateOwner(
        StoreId storeId,
        Guid ownerUserId,
        string ownerEmail,
        TimeProvider timeProvider)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        return new StoreMember(
            StoreMemberId.New(timeProvider),
            storeId,
            ownerUserId,
            ownerEmail,
            StoreMemberRole.Owner,
            StoreMemberStatus.Active,
            now,
            now);
    }

    internal static StoreMember CreateInvitation(
        StoreId storeId,
        string email,
        Guid? invitedUserId,
        StoreMemberRole role,
        TimeProvider timeProvider)
    {
        return new StoreMember(
            StoreMemberId.New(timeProvider),
            storeId,
            invitedUserId,
            email,
            role,
            StoreMemberStatus.Invited,
            timeProvider.GetUtcNow(),
            acceptedAt: null);
    }

    internal void Accept(Guid userId, string? normalizedEmail, TimeProvider timeProvider)
    {
        UserId = userId;
        if (normalizedEmail is not null)
        {
            Email = normalizedEmail;
        }

        Status = StoreMemberStatus.Active;
        AcceptedAt = timeProvider.GetUtcNow();
    }

    internal void ChangeRole(StoreMemberRole role)
    {
        Role = role;
    }
}
