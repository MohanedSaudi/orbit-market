export type ReviewStatus =
  | 'Pending'
  | 'Approved'
  | 'Rejected'
  | 'Deleted'
  | number;

export interface CreateReviewRequest {
  readonly orderLineId: string;
  readonly rating: number;
  readonly title?: string | null;
  readonly body: string;
  readonly authorDisplayName?: string | null;
}

export interface CreateReviewResponse {
  readonly reviewId: string;
  readonly orderLineId: string;
  readonly productId: string;
  readonly status: ReviewStatus;
  readonly createdAtUtc: string;
}

export interface ProductReviewItem {
  readonly reviewId: string;
  readonly productId: string;
  readonly authorDisplayName: string;
  readonly isAnonymized: boolean;
  readonly rating: number;
  readonly title: string;
  readonly body: string;
  readonly createdAtUtc: string;
}

export interface ListProductReviewsResponse {
  readonly productId: string;
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
  readonly items: readonly ProductReviewItem[];
}

export interface RatingSummaryResponse {
  readonly productId: string;
  readonly averageRating: number;
  readonly reviewCount: number;
  readonly oneStarCount: number;
  readonly twoStarCount: number;
  readonly threeStarCount: number;
  readonly fourStarCount: number;
  readonly fiveStarCount: number;
}
