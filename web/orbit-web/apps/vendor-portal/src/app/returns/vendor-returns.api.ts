import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  ListVendorPickListResponse,
  ListVendorShipmentsResponse,
} from '../orders/vendor-orders.models';
import {
  CancelOrderLineRequest,
  CancelOrderLineResponse,
  CompleteReturnRequest,
  GetDamagedStockResponse,
  InspectReturnedItemRequest,
  InspectionResultDto,
  ListVendorReturnsResponse,
  ReceiveReturnRequest,
  ReceiveReturnResponse,
  RejectReturnRequest,
  VendorReturnRequestItem,
} from './vendor-returns.models';

@Injectable({ providedIn: 'root' })
export class VendorReturnsApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  listReturns(
    storeId: string,
    status?: string | null,
    limit = 50,
  ): Observable<ListVendorReturnsResponse> {
    const encodedId = encodeURIComponent(storeId.trim());
    let params = new HttpParams().set('limit', String(limit));
    if (status && status.trim().length > 0) {
      params = params.set('status', status.trim());
    }
    return this.bffHttp.get<ListVendorReturnsResponse>(
      `api/v1/ordering/stores/${encodedId}/returns`,
      params,
    );
  }

  approveReturn(returnRequestId: string): Observable<VendorReturnRequestItem> {
    const encodedId = encodeURIComponent(returnRequestId.trim());
    return this.bffHttp.post<VendorReturnRequestItem>(
      `api/v1/ordering/returns/${encodedId}/approve`,
      {},
    );
  }

  rejectReturn(
    returnRequestId: string,
    request: RejectReturnRequest,
  ): Observable<VendorReturnRequestItem> {
    const encodedId = encodeURIComponent(returnRequestId.trim());
    return this.bffHttp.post<VendorReturnRequestItem, RejectReturnRequest>(
      `api/v1/ordering/returns/${encodedId}/reject`,
      request,
    );
  }

  completeReturn(
    returnRequestId: string,
    request: CompleteReturnRequest = {},
  ): Observable<VendorReturnRequestItem> {
    const encodedId = encodeURIComponent(returnRequestId.trim());
    return this.bffHttp.post<VendorReturnRequestItem, CompleteReturnRequest>(
      `api/v1/ordering/returns/${encodedId}/complete`,
      request,
    );
  }

  listShipments(
    storeId: string,
    limit = 50,
  ): Observable<ListVendorShipmentsResponse> {
    const encodedId = encodeURIComponent(storeId.trim());
    const params = new HttpParams().set('limit', String(limit));
    return this.bffHttp.get<ListVendorShipmentsResponse>(
      `api/v1/fulfillment/stores/${encodedId}/shipments`,
      params,
    );
  }

  receiveReturn(
    shipmentId: string,
    request: ReceiveReturnRequest = {},
  ): Observable<ReceiveReturnResponse> {
    const encodedId = encodeURIComponent(shipmentId.trim());
    return this.bffHttp.post<ReceiveReturnResponse, ReceiveReturnRequest>(
      `api/v1/fulfillment/shipments/${encodedId}/receive-return`,
      request,
    );
  }

  inspectReturnedItem(
    subOrderId: string,
    request: InspectReturnedItemRequest,
  ): Observable<InspectionResultDto> {
    const encodedId = encodeURIComponent(subOrderId.trim());
    return this.bffHttp.post<InspectionResultDto, InspectReturnedItemRequest>(
      `api/v1/inventory/returns/${encodedId}/inspect`,
      request,
    );
  }

  listDamagedStock(
    storeId: string,
    limit = 50,
  ): Observable<GetDamagedStockResponse> {
    const encodedId = encodeURIComponent(storeId.trim());
    const params = new HttpParams().set('limit', String(limit));
    return this.bffHttp.get<GetDamagedStockResponse>(
      `api/v1/inventory/stores/${encodedId}/damaged-stock`,
      params,
    );
  }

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

  cancelOrderLine(
    subOrderId: string,
    orderLineId: string,
    request: CancelOrderLineRequest,
  ): Observable<CancelOrderLineResponse> {
    const encodedSubOrder = encodeURIComponent(subOrderId.trim());
    const encodedLine = encodeURIComponent(orderLineId.trim());
    return this.bffHttp.post<CancelOrderLineResponse, CancelOrderLineRequest>(
      `api/v1/ordering/orders/${encodedSubOrder}/lines/${encodedLine}/cancel`,
      request,
    );
  }
}
