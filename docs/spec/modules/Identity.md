# Module: Identity

- Subdomain type: **supporting**
- Style: Clean Architecture, five projects (Contracts, Domain, Application, Infrastructure, Presentation)
- Schema: `identity`
- Note: sessions, revocation, security events; Keycloak is the engine
- Public API: `IIdentityApi` in `Orbit.Modules.Identity.Contracts`

## Features, aggregates and use cases

### UserProfiles
- Domain types: UserProfile, UserProfileErrors, IUserProfileRepository, Email, PhoneNumber
- Domain events: UserRegistered, EmailVerified, UserDeletionRequested, UserAnonymized
- Commands: RegisterUserProfile, VerifyEmail, RequestAccountDeletion, AnonymizeUser
- Queries: GetMyProfile

### Sessions
- Domain types: UserSession, SessionStatus, SessionErrors, IUserSessionRepository
- Domain events: SessionStarted, SessionRevoked
- Commands: StartSession, RevokeSession, RevokeAllSessions, HandleBackChannelLogout
- Queries: ListMySessions

### Security
- Domain types: SecurityIncident, SecurityEvent, IncidentSeverity, ISecurityIncidentRepository
- Domain events: SecurityIncidentRaised, AccountLocked, PasswordChanged, MfaEnrolled
- Commands: RaiseSecurityIncident, RecordPasswordChanged, RecordMfaEnrolled, RecordAccountLocked
- Queries: ListSecurityEvents

### Roles
- Domain types: RoleAssignment, RoleName, IRoleAssignmentRepository
- Domain events: RoleGranted, RoleRevoked, UserSuspended
- Commands: GrantRole, RevokeRole, SuspendUser, ReinstateUser
- Queries: GetUserRoles

## Aggregate invariants

| Aggregate | Commands | Events | Invariants |
|---|---|---|---|
| UserSession (Identity) | Start, Rotate, Revoke | SessionRevoked, RefreshTokenReuseDetected | A revoked session never becomes active again |

## Policies handled here

| Whenever | Then | Owner |
|---|---|---|
| SessionRevoked | Write revocation entry to Redis | Identity |

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|
| `UserRegistered` | Keycloak webhook, profile created | Notifications: send welcome email<br>Reporting: count registration |
| `EmailVerified` | Verification link opened | Ordering: allow checkout for this user<br>Notifications: confirm |
| `SessionRevoked` | Logout, revoke, reuse or password change *(writes Redis `sid`/`not-before` synchronously before outbox publish)* | Notifications: optional new-device alert<br>Reporting: security audit |
| `SecurityIncidentRaised` | Refresh token reuse or abnormal login | Notifications: alert user and security team<br>Reporting: security board |
| `PasswordChanged` | Reset or change | Identity: revoke all other sessions<br>Notifications: security email |
| `MfaEnrolled` | Second factor confirmed | Notifications: security email |
| `AccountLocked` | Brute-force threshold reached | Notifications: unlock instructions<br>Reporting: security board |
| `UserSuspended` | Admin action | Identity: revoke all sessions with a not-before time<br>Ordering: block new checkouts |
| `UserDeletionRequested` | Buyer asks to delete the account | Ordering: anonymize addresses after the grace period<br>Reviews: anonymize author<br>Notifications: remove preferences |
| `UserAnonymized` | Grace period ends | Every module: erase its personal data and confirm |

## Integration events consumed

- `VendorApproved` (from Vendors)
- `StaffInvited` (from Vendors)

> **Security note (`AR-04`):** Internal webhook/audit commands (`StartSession`, `HandleBackChannelLogout`, `RaiseSecurityIncident`, `RecordPasswordChanged`, `RecordMfaEnrolled`, `RecordAccountLocked`) are invoked from signed Keycloak webhooks or BFF callbacks — **never** exposed as public client REST endpoints.

## User stories

- **US-IAM-01** [R1] As a guest, I want to register and verify my email, so that I can place orders.
  - Given a new email, when I submit valid data, then an account is created, a verification email is sent and checkout stays blocked until verified
  - Given an email that already exists, when I register, then the response is identical to a new registration (no account enumeration)
- **US-IAM-02** [R1] As a buyer, I want to enrol TOTP or a passkey, so that my account is safer.
  - Given I am signed in, when I confirm a valid code, then MFA is required from the next login and 10 single-use recovery codes are shown once
- **US-IAM-03** [R1] As a buyer, I want to see and revoke my sessions, so that a lost phone cannot access my account.
  - Given two active sessions, when I revoke one, then its tokens are rejected within 5 seconds and its refresh token is dead
- **US-IAM-04** [R1] As the platform, I want refresh token reuse detected, so that stolen tokens are neutralised.
  - Given a rotated refresh token, when it is presented again, then the whole session is revoked and a SecurityIncident is raised
- **US-IAM-05** [R1] As a vendor owner, I want to be asked for MFA before changing bank details, so that a hijacked session cannot redirect my money.
  - Given I signed in with a password only, when I change payout bank details, then I must pass MFA first, and payouts to the new account wait for the cooling-off period
- **US-VEN-02** [R1] As an admin, I want to approve or reject an application with a reason, so that vendors are vetted and informed.
  - Given a pending application, when I approve, then a Store exists, the owner gets the VendorOwner role and receives an email
- **US-ADM-01** [R2] As a support agent, I want to impersonate a buyer with a reason, so that I can reproduce their problem.
  - Given an agent, when starts impersonation, then a reason is required and every action is audited with both identities

## Expected files

```
Identity/  # sessions, revocation, security events; Keycloak is the engine
  Orbit.Modules.Identity.Contracts/  # public surface: the only project other modules may reference
    IIdentityApi.cs  # synchronous public API
    Dtos/
      UserProfilesDto.cs
      SessionsDto.cs
      SecurityDto.cs
      RolesDto.cs
    IntegrationEvents/
      UserRegisteredIntegrationEvent.cs
      EmailVerifiedIntegrationEvent.cs
      SessionRevokedIntegrationEvent.cs
      SecurityIncidentRaisedIntegrationEvent.cs
      PasswordChangedIntegrationEvent.cs
      MfaEnrolledIntegrationEvent.cs
      AccountLockedIntegrationEvent.cs
      UserSuspendedIntegrationEvent.cs
      UserDeletionRequestedIntegrationEvent.cs
      UserAnonymizedIntegrationEvent.cs
  Orbit.Modules.Identity.Domain/  # aggregates, value objects, rules; references nothing but BuildingBlocks.Domain
    UserProfiles/
      UserProfile.cs
      UserProfileErrors.cs
      IUserProfileRepository.cs
      Email.cs
      PhoneNumber.cs
      Events/
        UserRegisteredDomainEvent.cs
        EmailVerifiedDomainEvent.cs
        UserDeletionRequestedDomainEvent.cs
        UserAnonymizedDomainEvent.cs
    Sessions/
      UserSession.cs
      SessionStatus.cs
      SessionErrors.cs
      IUserSessionRepository.cs
      Events/
        SessionStartedDomainEvent.cs
        SessionRevokedDomainEvent.cs
    Security/
      SecurityIncident.cs
      SecurityEvent.cs
      IncidentSeverity.cs
      ISecurityIncidentRepository.cs
      Events/
        SecurityIncidentRaisedDomainEvent.cs
        AccountLockedDomainEvent.cs
        PasswordChangedDomainEvent.cs
        MfaEnrolledDomainEvent.cs
    Roles/
      RoleAssignment.cs
      RoleName.cs
      IRoleAssignmentRepository.cs
      Events/
        RoleGrantedDomainEvent.cs
        RoleRevokedDomainEvent.cs
        UserSuspendedDomainEvent.cs
  Orbit.Modules.Identity.Application/  # use cases, one folder per use case
    PublicApi/
      IdentityApi.cs  # implements the Contracts interface
    UserProfiles/
      RegisterUserProfile/
        RegisterUserProfileCommand.cs
        RegisterUserProfileCommandHandler.cs
        RegisterUserProfileCommandValidator.cs
      VerifyEmail/
        VerifyEmailCommand.cs
        VerifyEmailCommandHandler.cs
        VerifyEmailCommandValidator.cs
      RequestAccountDeletion/
        RequestAccountDeletionCommand.cs
        RequestAccountDeletionCommandHandler.cs
        RequestAccountDeletionCommandValidator.cs
      AnonymizeUser/
        AnonymizeUserCommand.cs
        AnonymizeUserCommandHandler.cs
        AnonymizeUserCommandValidator.cs
      GetMyProfile/
        GetMyProfileQuery.cs
        GetMyProfileQueryHandler.cs
        GetMyProfileResponse.cs
      DomainEventHandlers/
        UserRegisteredDomainEventHandler.cs
        EmailVerifiedDomainEventHandler.cs
        UserDeletionRequestedDomainEventHandler.cs
        UserAnonymizedDomainEventHandler.cs
    Sessions/
      StartSession/
        StartSessionCommand.cs
        StartSessionCommandHandler.cs
        StartSessionCommandValidator.cs
      RevokeSession/
        RevokeSessionCommand.cs
        RevokeSessionCommandHandler.cs
        RevokeSessionCommandValidator.cs
      RevokeAllSessions/
        RevokeAllSessionsCommand.cs
        RevokeAllSessionsCommandHandler.cs
        RevokeAllSessionsCommandValidator.cs
      HandleBackChannelLogout/
        HandleBackChannelLogoutCommand.cs
        HandleBackChannelLogoutCommandHandler.cs
        HandleBackChannelLogoutCommandValidator.cs
      ListMySessions/
        ListMySessionsQuery.cs
        ListMySessionsQueryHandler.cs
        ListMySessionsResponse.cs
      DomainEventHandlers/
        SessionStartedDomainEventHandler.cs
        SessionRevokedDomainEventHandler.cs
    Security/
      RaiseSecurityIncident/
        RaiseSecurityIncidentCommand.cs
        RaiseSecurityIncidentCommandHandler.cs
        RaiseSecurityIncidentCommandValidator.cs
      RecordPasswordChanged/
        RecordPasswordChangedCommand.cs
        RecordPasswordChangedCommandHandler.cs
        RecordPasswordChangedCommandValidator.cs
      RecordMfaEnrolled/
        RecordMfaEnrolledCommand.cs
        RecordMfaEnrolledCommandHandler.cs
        RecordMfaEnrolledCommandValidator.cs
      RecordAccountLocked/
        RecordAccountLockedCommand.cs
        RecordAccountLockedCommandHandler.cs
        RecordAccountLockedCommandValidator.cs
      ListSecurityEvents/
        ListSecurityEventsQuery.cs
        ListSecurityEventsQueryHandler.cs
        ListSecurityEventsResponse.cs
      DomainEventHandlers/
        SecurityIncidentRaisedDomainEventHandler.cs
        AccountLockedDomainEventHandler.cs
        PasswordChangedDomainEventHandler.cs
        MfaEnrolledDomainEventHandler.cs
    Roles/
      GrantRole/
        GrantRoleCommand.cs
        GrantRoleCommandHandler.cs
        GrantRoleCommandValidator.cs
      RevokeRole/
        RevokeRoleCommand.cs
        RevokeRoleCommandHandler.cs
        RevokeRoleCommandValidator.cs
      SuspendUser/
        SuspendUserCommand.cs
        SuspendUserCommandHandler.cs
        SuspendUserCommandValidator.cs
      ReinstateUser/
        ReinstateUserCommand.cs
        ReinstateUserCommandHandler.cs
        ReinstateUserCommandValidator.cs
      GetUserRoles/
        GetUserRolesQuery.cs
        GetUserRolesQueryHandler.cs
        GetUserRolesResponse.cs
      DomainEventHandlers/
        RoleGrantedDomainEventHandler.cs
        RoleRevokedDomainEventHandler.cs
        UserSuspendedDomainEventHandler.cs
    IntegrationEventHandlers/  # consumers, each idempotent through the inbox
      OnVendorApprovedHandler.cs
      OnStaffInvitedHandler.cs
    Abstractions/
      IIdentityUnitOfWork.cs
  Orbit.Modules.Identity.Infrastructure/  # EF Core, outbox, adapters
    Persistence/
      IdentityDbContext.cs  # schema: identity
      IdentityDbContextFactory.cs  # design-time
      Migrations/
        0001_Initial.cs
    UserProfiles/
      UserProfileConfiguration.cs
      UserProfileRepository.cs
    Sessions/
      UserSessionConfiguration.cs
      UserSessionRepository.cs
    Security/
      SecurityIncidentConfiguration.cs
      SecurityIncidentRepository.cs
    Roles/
      RoleAssignmentConfiguration.cs
      RoleAssignmentRepository.cs
    Messaging/
      IdentityConsumers.cs  # queue bindings
      IdentityOutboxConfiguration.cs
      IdentityInboxConfiguration.cs
    Keycloak/  # anti-corruption layer
      KeycloakAdminClient.cs
      KeycloakOptions.cs
      KeycloakWebhookValidator.cs
      KeycloakEventMapper.cs
      KeycloakRoleSynchronizer.cs
    Redis/
      SessionRevocationStore.cs
      NotBeforeStore.cs
    IdentityModule.cs  # DI registration
    IdentityOptions.cs
  Orbit.Modules.Identity.Presentation/  # minimal API endpoints
    IdentityEndpoints.cs  # MapGroup and policies
    UserProfiles/
      RegisterUserProfileEndpoint.cs
      VerifyEmailEndpoint.cs
      RequestAccountDeletionEndpoint.cs
      AnonymizeUserEndpoint.cs
      GetMyProfileEndpoint.cs
      RegisterUserProfileRequest.cs
      VerifyEmailRequest.cs
      RequestAccountDeletionRequest.cs
      AnonymizeUserRequest.cs
    Sessions/
      StartSessionEndpoint.cs
      RevokeSessionEndpoint.cs
      RevokeAllSessionsEndpoint.cs
      HandleBackChannelLogoutEndpoint.cs
      ListMySessionsEndpoint.cs
      StartSessionRequest.cs
      RevokeSessionRequest.cs
      RevokeAllSessionsRequest.cs
      HandleBackChannelLogoutRequest.cs
    Security/
      RaiseSecurityIncidentEndpoint.cs
      RecordPasswordChangedEndpoint.cs
      RecordMfaEnrolledEndpoint.cs
      RecordAccountLockedEndpoint.cs
      ListSecurityEventsEndpoint.cs
      RaiseSecurityIncidentRequest.cs
      RecordPasswordChangedRequest.cs
      RecordMfaEnrolledRequest.cs
      RecordAccountLockedRequest.cs
    Roles/
      GrantRoleEndpoint.cs
      RevokeRoleEndpoint.cs
      SuspendUserEndpoint.cs
      ReinstateUserEndpoint.cs
      GetUserRolesEndpoint.cs
      GrantRoleRequest.cs
      RevokeRoleRequest.cs
      SuspendUserRequest.cs
      ReinstateUserRequest.cs
    Webhooks/
      KeycloakWebhookEndpoint.cs
      BackChannelLogoutEndpoint.cs
```
