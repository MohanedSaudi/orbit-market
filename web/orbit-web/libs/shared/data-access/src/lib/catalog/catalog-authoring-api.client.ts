import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { BffHttpClient } from '../bff-http.client';
import {
  CreateProductDraftRequest,
  GetCategoryTreeResponse,
  GetProductResponse,
  ProductSummaryDto,
  UpdateProductRequest,
} from './catalog-authoring.models';

@Injectable({ providedIn: 'root' })
export class CatalogAuthoringApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  getCategoryTree(
    includeInactive = false,
  ): Observable<GetCategoryTreeResponse> {
    const params = new HttpParams().set(
      'includeInactive',
      String(includeInactive),
    );
    return this.bffHttp.get<GetCategoryTreeResponse>(
      'api/v1/catalog/categories/tree',
      params,
    );
  }

  getProduct(productId: string): Observable<GetProductResponse> {
    const encodedId = encodeURIComponent(productId);
    return this.bffHttp.get<GetProductResponse>(
      `api/v1/catalog/products/${encodedId}`,
    );
  }

  createProductDraft(
    storeId: string,
    request: CreateProductDraftRequest,
  ): Observable<ProductSummaryDto> {
    const encodedStoreId = encodeURIComponent(storeId);
    return this.bffHttp.post<ProductSummaryDto, CreateProductDraftRequest>(
      `api/v1/catalog/stores/${encodedStoreId}/products`,
      request,
    );
  }

  updateProduct(
    productId: string,
    request: UpdateProductRequest,
  ): Observable<void> {
    const encodedId = encodeURIComponent(productId);
    return this.bffHttp.put<void, UpdateProductRequest>(
      `api/v1/catalog/products/${encodedId}`,
      request,
    );
  }

  submitProduct(productId: string): Observable<void> {
    const encodedId = encodeURIComponent(productId);
    return this.bffHttp.post<void>(
      `api/v1/catalog/products/${encodedId}/submit`,
      {},
    );
  }
}
