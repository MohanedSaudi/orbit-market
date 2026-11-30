export interface UserProfileDto {
  readonly userId: string;
  readonly keycloakSubjectId: string;
  readonly email: string | null;
  readonly phoneNumber: string | null;
  readonly displayName: string | null;
  readonly emailVerified: boolean;
  readonly emailVerifiedAt: string | null;
  readonly status: string;
  readonly createdAt: string;
}

export interface UserSessionDto {
  readonly sessionId: string;
  readonly userId: string;
  readonly keycloakSessionId: string;
  readonly status: string;
  readonly deviceInfo: string | null;
  readonly ipAddress: string | null;
  readonly startedAt: string;
  readonly lastRotatedAt: string | null;
  readonly expiresAt: string;
  readonly revokedAt: string | null;
}

export interface ListMySessionsResponse {
  readonly sessions: readonly UserSessionDto[];
}
