import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import {
  BffHttpClient,
  GetCategoryTreeResponse,
} from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  GetListingDetailsResponse,
  SearchListingsParams,
  SearchListingsResponse,
} from './catalog.models';

@Injectable({ providedIn: 'root' })
export class CatalogStorefrontApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  searchListings(
    params: SearchListingsParams,
  ): Observable<SearchListingsResponse> {
    let httpParams = new HttpParams().set(
      'pageSize',
      String(params.pageSize ?? 20),
    );

    const query = params.q?.trim();
    if (query) {
      httpParams = httpParams.set('q', query);
    }

    const categoryId = params.categoryId?.trim();
    if (categoryId) {
      httpParams = httpParams.set('categoryId', categoryId);
    }

    const brand = params.brand?.trim();
    if (brand) {
      httpParams = httpParams.set('brand', brand);
    }

    if (params.minPriceMinor !== undefined) {
      httpParams = httpParams.set(
        'minPriceMinor',
        String(params.minPriceMinor),
      );
    }

    if (params.maxPriceMinor !== undefined) {
      httpParams = httpParams.set(
        'maxPriceMinor',
        String(params.maxPriceMinor),
      );
    }

    if (params.minRating !== undefined) {
      httpParams = httpParams.set('minRating', String(params.minRating));
    }

    if (params.sortBy) {
      httpParams = httpParams.set('sortBy', params.sortBy);
    }

    const cursor = params.cursor?.trim();
    if (cursor) {
      httpParams = httpParams.set('cursor', cursor);
    }

    return this.bffHttp.get<SearchListingsResponse>(
      'api/v1/catalog/listings',
      httpParams,
    );
  }

  getListingDetails(listingId: string): Observable<GetListingDetailsResponse> {
    const encodedId = encodeURIComponent(listingId.trim());
    return this.bffHttp.get<GetListingDetailsResponse>(
      `api/v1/catalog/listings/${encodedId}`,
    );
  }

  getCategoryTree(): Observable<GetCategoryTreeResponse> {
    const params = new HttpParams().set('includeInactive', 'false');
    return this.bffHttp.get<GetCategoryTreeResponse>(
      'api/v1/catalog/categories/tree',
      params,
    );
  }
}
