import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  CheckoutStatusDto,
  StartCheckoutRequest,
  StartCheckoutResponse,
} from './checkout.models';

export const IDEMPOTENCY_KEY_HEADER = 'Idempotency-Key';

@Injectable({ providedIn: 'root' })
export class CheckoutApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  startCheckout(
    request: StartCheckoutRequest,
    idempotencyKey: string,
  ): Observable<StartCheckoutResponse> {
    return this.bffHttp.post<StartCheckoutResponse, StartCheckoutRequest>(
      'api/v1/ordering/checkout',
      request,
      {
        headers: {
          [IDEMPOTENCY_KEY_HEADER]: idempotencyKey,
        },
      },
    );
  }

  getCheckoutStatus(orderGroupId: string): Observable<CheckoutStatusDto> {
    const encodedId = encodeURIComponent(orderGroupId.trim());
    return this.bffHttp.get<CheckoutStatusDto>(
      `api/v1/ordering/checkout/${encodedId}`,
    );
  }
}
