import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  ListPendingReviewsResponse,
  ModerateReviewRequest,
  ModerateReviewResponse,
} from './review-moderation.models';

@Injectable({ providedIn: 'root' })
export class AdminReviewModerationApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  listPendingReviews(
    page = 1,
    pageSize = 20,
  ): Observable<ListPendingReviewsResponse> {
    const params = new HttpParams()
      .set('page', String(page))
      .set('pageSize', String(pageSize));
    return this.bffHttp.get<ListPendingReviewsResponse>(
      'api/v1/reviews/pending',
      params,
    );
  }

  moderateReview(
    reviewId: string,
    request: ModerateReviewRequest,
  ): Observable<ModerateReviewResponse> {
    const encodedId = encodeURIComponent(reviewId.trim());
    return this.bffHttp.post<ModerateReviewResponse, ModerateReviewRequest>(
      `api/v1/reviews/${encodedId}/moderate`,
      request,
    );
  }
}
