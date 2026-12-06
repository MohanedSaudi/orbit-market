import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  CreateShipmentRequest,
  CreateShipmentResponse,
  ListVendorPickListResponse,
  ListVendorShipmentsResponse,
  SubOrderTransitionResponse,
} from './vendor-orders.models';

@Injectable({ providedIn: 'root' })
export class VendorOrdersApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  listPickList(
    storeId: string,
    limit = 50,
  ): Observable<ListVendorPickListResponse> {
    const encodedId = encodeURIComponent(storeId.trim());
    const params = new HttpParams().set('limit', String(limit));
    return this.bffHttp.get<ListVendorPickListResponse>(
      `api/v1/ordering/stores/${encodedId}/pick-list`,
      params,
    );
  }

  packSubOrder(subOrderId: string): Observable<SubOrderTransitionResponse> {
    const encodedId = encodeURIComponent(subOrderId.trim());
    return this.bffHttp.post<SubOrderTransitionResponse>(
      `api/v1/ordering/orders/${encodedId}/pack`,
      {},
    );
  }

  createShipment(
    request: CreateShipmentRequest,
  ): Observable<CreateShipmentResponse> {
    return this.bffHttp.post<CreateShipmentResponse, CreateShipmentRequest>(
      'api/v1/fulfillment/shipments',
      request,
    );
  }

  listShipments(
    storeId: string,
    status?: string | null,
    limit = 50,
  ): Observable<ListVendorShipmentsResponse> {
    const encodedId = encodeURIComponent(storeId.trim());
    let params = new HttpParams().set('limit', String(limit));
    if (status && status.trim().length > 0) {
      params = params.set('status', status.trim());
    }
    return this.bffHttp.get<ListVendorShipmentsResponse>(
      `api/v1/fulfillment/stores/${encodedId}/shipments`,
      params,
    );
  }
}
