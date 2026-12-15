import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  PlanSubscriptionDto,
  VendorTierPlanResponse,
} from './tier-plan.models';

@Injectable({ providedIn: 'root' })
export class TierPlanApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  getTierAndPlan(storeId: string): Observable<VendorTierPlanResponse> {
    const encodedId = encodeURIComponent(storeId.trim());
    return this.bffHttp.get<VendorTierPlanResponse>(
      `api/v1/vendors/stores/${encodedId}/tier-plan`,
    );
  }

  subscribeProPlan(storeId: string): Observable<PlanSubscriptionDto> {
    const encodedId = encodeURIComponent(storeId.trim());
    return this.bffHttp.post<PlanSubscriptionDto, Record<string, never>>(
      `api/v1/vendors/stores/${encodedId}/plan/pro`,
      {},
    );
  }
}
