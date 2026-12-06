import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  ChangeBankDetailsRequest,
  ChangeBankDetailsResponse,
} from './vendor-payouts.models';

@Injectable({ providedIn: 'root' })
export class VendorPayoutsApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  changeBankDetails(
    storeId: string,
    request: ChangeBankDetailsRequest,
  ): Observable<ChangeBankDetailsResponse> {
    const encodedId = encodeURIComponent(storeId.trim());
    return this.bffHttp.put<
      ChangeBankDetailsResponse,
      ChangeBankDetailsRequest
    >(`api/v1/payments/vendors/${encodedId}/bank-details`, request);
  }
}
