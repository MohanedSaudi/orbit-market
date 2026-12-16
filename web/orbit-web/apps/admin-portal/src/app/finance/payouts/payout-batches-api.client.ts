import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import { PayoutBatchDto, SendPayoutsResponse } from './payout-batches.models';

@Injectable({ providedIn: 'root' })
export class PayoutBatchesApiClient {
  private readonly bff = inject(BffHttpClient);

  listBatches(status?: string): Observable<readonly PayoutBatchDto[]> {
    let params = new HttpParams();
    if (status && status.trim().length > 0) {
      params = params.set('status', status.trim());
    }
    return this.bff.get<readonly PayoutBatchDto[]>(
      '/api/v1/payments/payout-batches',
      params,
    );
  }

  getBatch(batchId: string): Observable<PayoutBatchDto> {
    const encodedId = encodeURIComponent(batchId.trim());
    return this.bff.get<PayoutBatchDto>(
      `/api/v1/payments/payout-batches/${encodedId}`,
    );
  }

  reviewBatch(batchId: string): Observable<PayoutBatchDto> {
    const encodedId = encodeURIComponent(batchId.trim());
    return this.bff.post<PayoutBatchDto, Record<string, never>>(
      `/api/v1/payments/payout-batches/${encodedId}/review`,
      {},
    );
  }

  approveBatch(batchId: string): Observable<SendPayoutsResponse> {
    const encodedId = encodeURIComponent(batchId.trim());
    return this.bff.post<SendPayoutsResponse, Record<string, never>>(
      `/api/v1/payments/payout-batches/${encodedId}/approve`,
      {},
    );
  }
}
