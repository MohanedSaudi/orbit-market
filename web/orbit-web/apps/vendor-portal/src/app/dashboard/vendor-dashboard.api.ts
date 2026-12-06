import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  VendorDashboardQuery,
  VendorDashboardResponse,
} from './vendor-dashboard.models';

@Injectable({ providedIn: 'root' })
export class VendorDashboardApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  getDashboard(
    storeId: string,
    query: VendorDashboardQuery = {},
  ): Observable<VendorDashboardResponse> {
    const encodedId = encodeURIComponent(storeId.trim());
    let params = new HttpParams().set(
      'currency',
      query.currency?.trim().toUpperCase() || 'EGP',
    );
    if (query.fromDate?.trim()) {
      params = params.set('fromDate', query.fromDate.trim());
    }
    if (query.toDate?.trim()) {
      params = params.set('toDate', query.toDate.trim());
    }

    return this.bffHttp.get<VendorDashboardResponse>(
      `api/v1/reporting/vendors/${encodedId}/dashboard`,
      params,
    );
  }
}
