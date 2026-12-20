import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  CreateReviewRequest,
  CreateReviewResponse,
  ListProductReviewsResponse,
  RatingSummaryResponse,
} from './reviews.models';

@Injectable({ providedIn: 'root' })
export class StorefrontReviewsApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  createReview(request: CreateReviewRequest): Observable<CreateReviewResponse> {
    return this.bffHttp.post<CreateReviewResponse, CreateReviewRequest>(
      'api/v1/reviews',
      request,
    );
  }

  listProductReviews(
    productId: string,
    page = 1,
    pageSize = 20,
  ): Observable<ListProductReviewsResponse> {
    const encodedId = encodeURIComponent(productId.trim());
    const params = new HttpParams()
      .set('page', String(page))
      .set('pageSize', String(pageSize));
    return this.bffHttp.get<ListProductReviewsResponse>(
      `api/v1/reviews/products/${encodedId}`,
      params,
    );
  }

  getRatingSummary(productId: string): Observable<RatingSummaryResponse> {
    const encodedId = encodeURIComponent(productId.trim());
    return this.bffHttp.get<RatingSummaryResponse>(
      `api/v1/reviews/products/${encodedId}/rating-summary`,
    );
  }

  deleteMyReview(reviewId: string): Observable<unknown> {
    const encodedId = encodeURIComponent(reviewId.trim());
    return this.bffHttp.delete<unknown>(`api/v1/reviews/${encodedId}`);
  }
}
