using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Vendors.Domain.Applications;
using Orbit.Modules.Vendors.Domain.Stores;
using Orbit.Modules.Vendors.Domain.Stores.Events;

namespace Orbit.Modules.Vendors.Domain.Tests.Stores;

public sealed class StoreTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateFromApproval_SeedsOneActiveOwnerScopedToStoreId()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid ownerId = Guid.CreateVersion7();
        VendorApplicationId appId = VendorApplicationId.New(clock);

        Result<Store> result = Store.CreateFromApproval(
            appId,
            ownerId,
            "owner@cairocrafts.eg",
            "Cairo Crafts",
            "حرف القاهرة",
            clock);

        Assert.True(result.IsSuccess);
        Store store = result.Value;
        Assert.True(store.IsActive);
        Assert.True(store.IsActiveOwner(ownerId));
        StoreMember owner = Assert.Single(store.Members);
        Assert.Equal(store.Id, owner.StoreId);
        Assert.Equal(StoreMemberRole.Owner, owner.Role);
        Assert.Equal(StoreMemberStatus.Active, owner.Status);
    }

    [Fact]
    public void RemoveMember_SoleActiveOwner_ReturnsOwnerRequired()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid ownerId = Guid.CreateVersion7();
        Store store = CreateStore(clock, ownerId);
        StoreMember soleOwner = Assert.Single(store.Members);

        Result result = store.RemoveMember(ownerId, soleOwner.Id, clock);

        Assert.True(result.IsFailure);
        Assert.Equal(StoreErrors.OwnerRequired, result.Error);
        Assert.Single(store.Members);
    }

    [Fact]
    public void RemoveMember_SoleActiveOwnerWhenSecondOwnerIsOnlyInvited_ReturnsOwnerRequired()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid ownerId = Guid.CreateVersion7();
        Store store = CreateStore(clock, ownerId);
        StoreMember soleOwner = Assert.Single(store.Members);

        Result<StoreMember> inviteResult = store.InviteStaff(
            ownerId,
            "coowner@cairocrafts.eg",
            Guid.CreateVersion7(),
            StoreMemberRole.Owner,
            clock);
        Assert.True(inviteResult.IsSuccess);

        Result removeResult = store.RemoveMember(ownerId, soleOwner.Id, clock);

        Assert.True(removeResult.IsFailure);
        Assert.Equal(StoreErrors.OwnerRequired, removeResult.Error);
    }

    [Fact]
    public void ChangeMemberRole_DemotingSoleActiveOwner_ReturnsOwnerRequired()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid ownerId = Guid.CreateVersion7();
        Store store = CreateStore(clock, ownerId);
        StoreMember soleOwner = Assert.Single(store.Members);

        Result result = store.ChangeMemberRole(ownerId, soleOwner.Id, StoreMemberRole.Staff, clock);

        Assert.True(result.IsFailure);
        Assert.Equal(StoreErrors.OwnerRequired, result.Error);
        Assert.Equal(StoreMemberRole.Owner, soleOwner.Role);
    }

    [Fact]
    public void RemoveMember_WhenTwoActiveOwnersExist_AllowsRemovingOneAndBlocksLast()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid owner1Id = Guid.CreateVersion7();
        Guid owner2Id = Guid.CreateVersion7();
        Store store = CreateStore(clock, owner1Id);
        StoreMember owner1 = Assert.Single(store.Members);

        StoreMember owner2 = store.InviteStaff(owner1Id, "owner2@cairocrafts.eg", owner2Id, StoreMemberRole.Owner, clock).Value;
        Assert.True(store.AcceptInvitation(owner2.Id, owner2Id, "owner2@cairocrafts.eg", clock).IsSuccess);

        Assert.True(store.RemoveMember(owner2Id, owner1.Id, clock).IsSuccess);
        Assert.False(store.IsActiveOwner(owner1Id));
        Assert.True(store.IsActiveOwner(owner2Id));

        Result removeLast = store.RemoveMember(owner2Id, owner2.Id, clock);
        Assert.True(removeLast.IsFailure);
        Assert.Equal(StoreErrors.OwnerRequired, removeLast.Error);
    }

    [Fact]
    public void OwnerActions_InvokedByNonOwnerOrOtherStoreOwner_ReturnUnauthorizedStoreAction()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid ownerId = Guid.CreateVersion7();
        Guid staffId = Guid.CreateVersion7();
        Guid outsiderId = Guid.CreateVersion7();
        Store store = CreateStore(clock, ownerId);

        StoreMember staff = store.InviteStaff(ownerId, "staff@cairocrafts.eg", staffId, StoreMemberRole.Staff, clock).Value;
        Assert.True(store.AcceptInvitation(staff.Id, staffId, "staff@cairocrafts.eg", clock).IsSuccess);

        Result<StoreMember> staffInvite = store.InviteStaff(staffId, "x@cairocrafts.eg", null, StoreMemberRole.Staff, clock);
        Result outsiderRemove = store.RemoveMember(outsiderId, staff.Id, clock);
        Result staffProfileEdit = store.UpdateProfile(staffId, "Hijacked", null, StoreSettings.Empty, clock);

        Assert.Equal(StoreErrors.UnauthorizedStoreAction, staffInvite.Error);
        Assert.Equal(StoreErrors.UnauthorizedStoreAction, outsiderRemove.Error);
        Assert.Equal(StoreErrors.UnauthorizedStoreAction, staffProfileEdit.Error);
    }

    [Fact]
    public void InviteStaff_And_SuspendReinstate_RaiseExpectedDomainEvents()
    {
        FakeTimeProvider clock = new(BaseNow);
        Guid ownerId = Guid.CreateVersion7();
        Store store = CreateStore(clock, ownerId);

        Result<StoreMember> invite = store.InviteStaff(ownerId, "ops@cairocrafts.eg", null, StoreMemberRole.Staff, clock);
        Assert.True(invite.IsSuccess);
        Assert.Single(store.DomainEvents.OfType<StaffInvitedDomainEvent>());

        Result suspend = store.Suspend("Compliance review", clock);
        Assert.True(suspend.IsSuccess);
        Assert.False(store.IsActive);
        Assert.Single(store.DomainEvents.OfType<VendorSuspendedDomainEvent>());

        Result reinstate = store.Reinstate(clock);
        Assert.True(reinstate.IsSuccess);
        Assert.True(store.IsActive);
        Assert.Single(store.DomainEvents.OfType<VendorReinstatedDomainEvent>());
    }

    private static Store CreateStore(FakeTimeProvider clock, Guid ownerUserId)
    {
        Result<Store> result = Store.CreateFromApproval(
            VendorApplicationId.New(clock),
            ownerUserId,
            "owner@cairocrafts.eg",
            "Cairo Crafts",
            null,
            clock);

        Assert.True(result.IsSuccess);
        return result.Value;
    }
}
