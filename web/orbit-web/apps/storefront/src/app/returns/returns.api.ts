import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  GetOrderTimelineResponse,
  ListBuyerOrdersResponse,
} from '../orders/orders.models';
import { RequestReturnRequest, ReturnRequestResponse } from './returns.models';

@Injectable({ providedIn: 'root' })
export class StorefrontReturnsApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  listBuyerOrders(limit = 50): Observable<ListBuyerOrdersResponse> {
    const params = new HttpParams().set('limit', String(limit));
    return this.bffHttp.get<ListBuyerOrdersResponse>(
      'api/v1/ordering/orders',
      params,
    );
  }

  getOrderTimeline(subOrderId: string): Observable<GetOrderTimelineResponse> {
    const encodedId = encodeURIComponent(subOrderId.trim());
    return this.bffHttp.get<GetOrderTimelineResponse>(
      `api/v1/ordering/orders/${encodedId}/timeline`,
    );
  }

  requestReturn(
    subOrderId: string,
    request: RequestReturnRequest,
  ): Observable<ReturnRequestResponse> {
    const encodedId = encodeURIComponent(subOrderId.trim());
    return this.bffHttp.post<ReturnRequestResponse, RequestReturnRequest>(
      `api/v1/ordering/orders/${encodedId}/returns`,
      request,
    );
  }

  getReturn(returnRequestId: string): Observable<ReturnRequestResponse> {
    const encodedId = encodeURIComponent(returnRequestId.trim());
    return this.bffHttp.get<ReturnRequestResponse>(
      `api/v1/ordering/returns/${encodedId}`,
    );
  }
}
