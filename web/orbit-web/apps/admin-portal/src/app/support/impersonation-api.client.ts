import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  BffUserImpersonationPayload,
  StartImpersonationRequest,
  StartImpersonationResponse,
  StopImpersonationRequest,
} from './impersonation.models';

@Injectable({ providedIn: 'root' })
export class ImpersonationApiClient {
  private readonly bff = inject(BffHttpClient);

  getCurrentUser(): Observable<BffUserImpersonationPayload> {
    return this.bff.get<BffUserImpersonationPayload>('/bff/user');
  }

  start(
    request: StartImpersonationRequest,
  ): Observable<StartImpersonationResponse> {
    return this.bff.post<StartImpersonationResponse, StartImpersonationRequest>(
      '/bff/impersonation/start',
      request,
    );
  }

  stop(request: StopImpersonationRequest = {}): Observable<void> {
    return this.bff.post<void, StopImpersonationRequest>(
      '/bff/impersonation/stop',
      request,
    );
  }
}
