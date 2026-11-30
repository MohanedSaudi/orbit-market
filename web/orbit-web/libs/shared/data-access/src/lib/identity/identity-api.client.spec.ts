import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { IdentityApiClient } from './identity-api.client';
import { ListMySessionsResponse, UserProfileDto } from './identity.models';

describe('IdentityApiClient', () => {
  let api: IdentityApiClient;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(IdentityApiClient);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('calls GET /bff/api/identity/profiles/me with credentials', () => {
    let result: UserProfileDto | undefined;
    const mockProfile: UserProfileDto = {
      userId: 'u-1',
      keycloakSubjectId: 'sub-1',
      email: 'buyer@orbit.test',
      phoneNumber: '+201001234567',
      displayName: 'Sara Ali',
      emailVerified: true,
      emailVerifiedAt: '2026-10-01T10:00:00Z',
      status: 'Active',
      createdAt: '2026-10-01T09:00:00Z',
    };

    api.getMyProfile().subscribe((profile) => {
      result = profile;
    });

    const req = httpTesting.expectOne('/bff/api/identity/profiles/me');
    expect(req.request.method).toBe('GET');
    expect(req.request.withCredentials).toBe(true);
    req.flush(mockProfile);

    expect(result).toEqual(mockProfile);
  });

  it('calls GET /bff/api/identity/sessions with credentials', () => {
    let result: ListMySessionsResponse | undefined;
    const mockSessions: ListMySessionsResponse = {
      sessions: [
        {
          sessionId: 'sess-1',
          userId: 'u-1',
          keycloakSessionId: 'kc-sid-1',
          status: 'Active',
          deviceInfo: 'iPhone 16',
          ipAddress: '197.55.10.2',
          startedAt: '2026-11-30T12:00:00Z',
          lastRotatedAt: null,
          expiresAt: '2026-12-01T12:00:00Z',
          revokedAt: null,
        },
      ],
    };

    api.listMySessions().subscribe((response) => {
      result = response;
    });

    const req = httpTesting.expectOne('/bff/api/identity/sessions');
    expect(req.request.method).toBe('GET');
    expect(req.request.withCredentials).toBe(true);
    req.flush(mockSessions);

    expect(result).toEqual(mockSessions);
  });

  it('calls DELETE /bff/api/identity/sessions/{id} with credentials', () => {
    let completed = false;

    api.revokeSession('sess-lost-phone', 'Lost device').subscribe({
      complete: () => {
        completed = true;
      },
    });

    const req = httpTesting.expectOne(
      '/bff/api/identity/sessions/sess-lost-phone',
    );
    expect(req.request.method).toBe('DELETE');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.body).toEqual({ reason: 'Lost device' });
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(completed).toBe(true);
  });

  it('calls POST /bff/api/identity/sessions/revoke-all with credentials', () => {
    let completed = false;

    api.revokeAllSessions('Security reset').subscribe({
      complete: () => {
        completed = true;
      },
    });

    const req = httpTesting.expectOne('/bff/api/identity/sessions/revoke-all');
    expect(req.request.method).toBe('POST');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.body).toEqual({ reason: 'Security reset' });
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(completed).toBe(true);
  });
});
