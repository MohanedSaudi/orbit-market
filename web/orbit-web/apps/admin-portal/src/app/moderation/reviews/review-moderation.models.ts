export interface ModerateReviewRequest {
  readonly approve: boolean;
  readonly reason?: string | null;
}

export interface ModerateReviewResponse {
  readonly reviewId: string;
  readonly status: string | number;
  readonly moderatedAtUtc: string;
}

export interface PendingReviewItem {
  readonly reviewId: string;
  readonly productId: string;
  readonly authorDisplayName: string;
  readonly rating: number;
  readonly title: string;
  readonly body: string;
  readonly createdAtUtc: string;
}

export interface ListPendingReviewsResponse {
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
  readonly items: readonly PendingReviewItem[];
}
