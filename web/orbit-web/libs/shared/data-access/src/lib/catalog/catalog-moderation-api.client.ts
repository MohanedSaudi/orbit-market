import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { BffHttpClient } from '../bff-http.client';
import {
  ListStoreProductsParams,
  ListVendorProductsResponse,
  RejectProductRequest,
} from './catalog-moderation.models';

@Injectable({ providedIn: 'root' })
export class CatalogModerationApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  listSubmittedProductsByStore(
    storeId: string,
    params?: ListStoreProductsParams,
  ): Observable<ListVendorProductsResponse> {
    const encodedStoreId = encodeURIComponent(storeId);
    let httpParams = new HttpParams().set(
      'status',
      params?.status ?? 'Submitted',
    );
    if (params?.limit !== undefined) {
      httpParams = httpParams.set('limit', String(params.limit));
    }
    if (params?.cursorCreatedAt) {
      httpParams = httpParams.set('cursorCreatedAt', params.cursorCreatedAt);
    }
    if (params?.cursorId) {
      httpParams = httpParams.set('cursorId', params.cursorId);
    }

    return this.bffHttp.get<ListVendorProductsResponse>(
      `api/v1/catalog/stores/${encodedStoreId}/products`,
      httpParams,
    );
  }

  approveProduct(productId: string): Observable<void> {
    const encodedId = encodeURIComponent(productId);
    return this.bffHttp.post<void>(
      `api/v1/catalog/products/${encodedId}/approve`,
      {},
    );
  }

  rejectProduct(productId: string, reason: string): Observable<void> {
    const encodedId = encodeURIComponent(productId);
    const body: RejectProductRequest = { reason };
    return this.bffHttp.post<void, RejectProductRequest>(
      `api/v1/catalog/products/${encodedId}/reject`,
      body,
    );
  }
}
