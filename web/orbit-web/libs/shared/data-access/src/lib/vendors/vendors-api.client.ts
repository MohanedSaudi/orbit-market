import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { BffHttpClient } from '../bff-http.client';
import {
  ApproveApplicationResponse,
  ListPendingApplicationsParams,
  RejectApplicationRequest,
  SubmitVendorApplicationRequest,
  SubmitVendorApplicationResponse,
  VendorApplicationDto,
} from './vendors.models';

@Injectable({ providedIn: 'root' })
export class VendorsApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  submitApplication(
    request: SubmitVendorApplicationRequest,
  ): Observable<SubmitVendorApplicationResponse> {
    return this.bffHttp.post<
      SubmitVendorApplicationResponse,
      SubmitVendorApplicationRequest
    >('api/v1/vendors/applications', request);
  }

  getApplication(applicationId: string): Observable<VendorApplicationDto> {
    const encodedId = encodeURIComponent(applicationId);
    return this.bffHttp.get<VendorApplicationDto>(
      `api/v1/vendors/applications/${encodedId}`,
    );
  }

  listPendingApplications(
    params?: ListPendingApplicationsParams,
  ): Observable<readonly VendorApplicationDto[]> {
    let httpParams = new HttpParams();
    if (params?.limit !== undefined) {
      httpParams = httpParams.set('limit', String(params.limit));
    }
    if (params?.cursorCreatedAt) {
      httpParams = httpParams.set('cursorCreatedAt', params.cursorCreatedAt);
    }
    if (params?.cursorId) {
      httpParams = httpParams.set('cursorId', params.cursorId);
    }

    return this.bffHttp.get<readonly VendorApplicationDto[]>(
      'api/v1/vendors/applications/pending',
      httpParams,
    );
  }

  approveApplication(
    applicationId: string,
  ): Observable<ApproveApplicationResponse> {
    const encodedId = encodeURIComponent(applicationId);
    return this.bffHttp.post<ApproveApplicationResponse>(
      `api/v1/vendors/applications/${encodedId}/approve`,
      {},
    );
  }

  rejectApplication(applicationId: string, reason: string): Observable<void> {
    const encodedId = encodeURIComponent(applicationId);
    const body: RejectApplicationRequest = { reason };
    return this.bffHttp.post<void, RejectApplicationRequest>(
      `api/v1/vendors/applications/${encodedId}/reject`,
      body,
    );
  }
}
