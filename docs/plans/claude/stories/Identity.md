# Stories: Identity

## US-IAM-01 [R1] As a guest, I want to register and verify my email, so that I can place orders.

Modules: Identity, Notifications

- Given a new email, when I submit valid data, then an account is created, a verification email is sent and checkout stays blocked until verified
- Given an email that already exists, when I register, then the response is identical to a new registration (no account enumeration)

Tasks:
- IDE-006 Identity: RegisterUserProfile domain behavior and unit tests (STANDARD, S3, R1)
- IDE-007 Identity: RegisterUserProfile command, handler, validator (STANDARD, S3, R1)
- IDE-008 Identity: RegisterUserProfile endpoint, request and integration test (CHEAP, S3, R1)
- IDE-009 Identity: VerifyEmail domain behavior and unit tests (STANDARD, S3, R1)
- IDE-010 Identity: VerifyEmail command, handler, validator (STANDARD, S3, R1)
- IDE-011 Identity: VerifyEmail endpoint, request and integration test (CHEAP, S3, R1)

## US-IAM-02 [R1] As a buyer, I want to enrol TOTP or a passkey, so that my account is safer.

Modules: Identity

- Given I am signed in, when I confirm a valid code, then MFA is required from the next login and 10 single-use recovery codes are shown once

Tasks:
- IDE-046 Identity: RecordMfaEnrolled domain behavior and unit tests (STANDARD, S4, R1)
- IDE-047 Identity: RecordMfaEnrolled command, handler, validator (STANDARD, S5, R1)
- IDE-048 Identity: RecordMfaEnrolled endpoint, request and integration test (CHEAP, S5, R1)

## US-IAM-03 [R1] As a buyer, I want to see and revoke my sessions, so that a lost phone cannot access my account.

Modules: Identity, Redis

- Given two active sessions, when I revoke one, then its tokens are rejected within 5 seconds and its refresh token is dead

Tasks:
- IDE-035 Identity: ListMySessions query, Dapper SQL, response (STANDARD, S4, R1)
- IDE-036 Identity: ListMySessions endpoint and test (CHEAP, S4, R1)
- IDE-026 Identity: RevokeSession domain behavior and unit tests (STRONG, S4, R1)
- IDE-027 Identity: RevokeSession command, handler, validator (STRONG, S4, R1)
- IDE-028 Identity: RevokeSession endpoint, request and integration test (STANDARD, S4, R1)

## US-IAM-04 [R1] As the platform, I want refresh token reuse detected, so that stolen tokens are neutralised.

Modules: Identity

- Given a rotated refresh token, when it is presented again, then the whole session is revoked and a SecurityIncident is raised

Tasks:
- IDE-032 Identity: HandleBackChannelLogout domain behavior and unit tests (STRONG, S4, R1)
- IDE-033 Identity: HandleBackChannelLogout command, handler, validator (STRONG, S4, R1)
- IDE-034 Identity: HandleBackChannelLogout endpoint, request and integration test (STANDARD, S4, R1)
- IDE-040 Identity: RaiseSecurityIncident domain behavior and unit tests (STANDARD, S4, R1)
- IDE-041 Identity: RaiseSecurityIncident command, handler, validator (STANDARD, S4, R1)
- IDE-042 Identity: RaiseSecurityIncident endpoint, request and integration test (CHEAP, S4, R1)

