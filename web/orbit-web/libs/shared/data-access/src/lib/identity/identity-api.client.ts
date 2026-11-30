import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { BffHttpClient } from '../bff-http.client';
import { ListMySessionsResponse, UserProfileDto } from './identity.models';

@Injectable({ providedIn: 'root' })
export class IdentityApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  getMyProfile(): Observable<UserProfileDto> {
    return this.bffHttp.get<UserProfileDto>('api/identity/profiles/me');
  }

  listMySessions(): Observable<ListMySessionsResponse> {
    return this.bffHttp.get<ListMySessionsResponse>('api/identity/sessions');
  }

  revokeSession(sessionId: string, reason?: string): Observable<void> {
    const encodedId = encodeURIComponent(sessionId);
    const body = reason ? { reason } : undefined;
    return this.bffHttp.delete<void>(
      `api/identity/sessions/${encodedId}`,
      body,
    );
  }

  revokeAllSessions(reason?: string): Observable<void> {
    const body = reason ? { reason } : {};
    return this.bffHttp.post<void>('api/identity/sessions/revoke-all', body);
  }
}
