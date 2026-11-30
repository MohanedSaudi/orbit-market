using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.Roles.Events;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Tests;

public sealed class RoleAssignmentTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("buyer", "Buyer")]
    [InlineData("VendorOwner", "VendorOwner")]
    [InlineData("  vendorstaff ", "VendorStaff")]
    [InlineData("ADMIN", "Admin")]
    [InlineData("SupportAgent", "SupportAgent")]
    public void RoleName_Create_NormalizesCanonicalRoles(string raw, string expected)
    {
        Result<RoleName> result = RoleName.Create(raw);

        Assert.True(result.IsSuccess);
        Assert.Equal(expected, result.Value.Value);
        Assert.Equal(expected, result.Value.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("SuperUser")]
    public void RoleName_Create_ReturnsValidationError_ForUnknownRoles(string? raw)
    {
        Result<RoleName> result = RoleName.Create(raw);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public void Grant_AddsRoleAndRaisesEvent_AndRejectsDuplicateGrant()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserId userId = UserId.New(clock);
        RoleAssignment assignment = RoleAssignment.Create(userId, clock);

        Result firstGrant = assignment.Grant(RoleName.Buyer, clock);
        Assert.True(firstGrant.IsSuccess);
        Assert.Contains(RoleName.Buyer, assignment.Roles);
        RoleGrantedDomainEvent grantedEvent = Assert.Single(assignment.DomainEvents.OfType<RoleGrantedDomainEvent>());
        Assert.Equal(userId, grantedEvent.UserId);
        Assert.Equal(RoleName.Buyer.Value, grantedEvent.RoleName);

        Result duplicateGrant = assignment.Grant(RoleName.Buyer, clock);
        Assert.True(duplicateGrant.IsFailure);
        Assert.Equal(RoleAssignmentErrors.DuplicateRole, duplicateGrant.Error);
        Assert.Equal(ErrorType.Conflict, duplicateGrant.Error.Type);
    }

    [Fact]
    public void Revoke_RemovesAssignedRole_AndFailsWhenRoleMissingOrReasonEmpty()
    {
        FakeTimeProvider clock = new(BaseTime);
        RoleAssignment assignment = RoleAssignment.Create(UserId.New(clock), clock);
        assignment.Grant(RoleName.VendorOwner, clock);
        assignment.ClearDomainEvents();

        Result emptyReason = assignment.Revoke(RoleName.VendorOwner, " ", clock);
        Assert.True(emptyReason.IsFailure);
        Assert.Equal(ErrorType.Validation, emptyReason.Error.Type);

        Result missingRole = assignment.Revoke(RoleName.Admin, "Audit cleanup", clock);
        Assert.True(missingRole.IsFailure);
        Assert.Equal(RoleAssignmentErrors.RoleNotAssigned, missingRole.Error);

        Result revoked = assignment.Revoke(RoleName.VendorOwner, "Store closed", clock);
        Assert.True(revoked.IsSuccess);
        Assert.DoesNotContain(RoleName.VendorOwner, assignment.Roles);
        RoleRevokedDomainEvent revokedEvent = Assert.Single(assignment.DomainEvents.OfType<RoleRevokedDomainEvent>());
        Assert.Equal(RoleName.VendorOwner.Value, revokedEvent.RoleName);
        Assert.Equal("Store closed", revokedEvent.Reason);
    }

    [Fact]
    public void Suspend_BlocksNewGrants_AndReinstateRestoresEligibility()
    {
        FakeTimeProvider clock = new(BaseTime);
        UserId userId = UserId.New(clock);
        RoleAssignment assignment = RoleAssignment.Create(userId, clock);

        Assert.Equal(ErrorType.Validation, assignment.Suspend(" ", clock).Error.Type);

        Result suspended = assignment.Suspend("Fraud investigation", clock);
        Assert.True(suspended.IsSuccess);
        Assert.True(assignment.IsSuspended);
        Assert.Equal(BaseTime, assignment.SuspendedAt);
        Assert.Equal("Fraud investigation", assignment.SuspensionReason);
        UserSuspendedDomainEvent suspendedEvent = Assert.Single(assignment.DomainEvents.OfType<UserSuspendedDomainEvent>());
        Assert.Equal(userId, suspendedEvent.UserId);
        Assert.Equal("Fraud investigation", suspendedEvent.Reason);

        Assert.Equal(RoleAssignmentErrors.AlreadySuspended, assignment.Suspend("Again", clock).Error);
        Assert.Equal(RoleAssignmentErrors.UserSuspended, assignment.Grant(RoleName.Buyer, clock).Error);

        clock.Advance(TimeSpan.FromHours(2));
        Result reinstated = assignment.Reinstate(clock);
        Assert.True(reinstated.IsSuccess);
        Assert.False(assignment.IsSuspended);
        Assert.Null(assignment.SuspendedAt);
        Assert.Null(assignment.SuspensionReason);

        Assert.Equal(RoleAssignmentErrors.NotSuspended, assignment.Reinstate(clock).Error);
        Assert.True(assignment.Grant(RoleName.Buyer, clock).IsSuccess);
    }
}
