import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  CancelOrderRequest,
  CancelOrderResponse,
  GetOrderTimelineResponse,
  ListBuyerOrdersResponse,
  TrackShipmentResponse,
} from './orders.models';

@Injectable({ providedIn: 'root' })
export class OrdersApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  listBuyerOrders(
    status?: string | null,
    limit = 50,
  ): Observable<ListBuyerOrdersResponse> {
    let params = new HttpParams().set('limit', String(limit));
    if (status && status.trim().length > 0) {
      params = params.set('status', status.trim());
    }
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

  cancelOrder(
    subOrderId: string,
    request: CancelOrderRequest,
  ): Observable<CancelOrderResponse> {
    const encodedId = encodeURIComponent(subOrderId.trim());
    return this.bffHttp.post<CancelOrderResponse, CancelOrderRequest>(
      `api/v1/ordering/orders/${encodedId}/cancel`,
      request,
    );
  }

  trackShipment(shipmentId: string): Observable<TrackShipmentResponse> {
    const encodedId = encodeURIComponent(shipmentId.trim());
    return this.bffHttp.get<TrackShipmentResponse>(
      `api/v1/fulfillment/shipments/${encodedId}/tracking`,
    );
  }
}
