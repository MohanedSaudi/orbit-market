import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { BffHttpClient } from '../bff-http.client';
import {
  CouponDto,
  CreateCouponRequest,
  CreatePromotionRequest,
  ListCampaignsParams,
  ListCouponsParams,
  ListPromotionsParams,
  OptInPlatformCampaignRequest,
  PlatformCampaignDto,
  PromotionDto,
  UpdateCouponRequest,
  UpdatePromotionRequest,
} from './pricing.models';

@Injectable({ providedIn: 'root' })
export class PricingService {
  private readonly bffHttp = inject(BffHttpClient);

  listPromotions(
    params?: ListPromotionsParams,
  ): Observable<readonly PromotionDto[]> {
    return this.bffHttp.get<readonly PromotionDto[]>(
      'api/v1/pricing/promotions',
      this.buildListParams(params),
    );
  }

  getPromotion(promotionId: string): Observable<PromotionDto> {
    const encodedId = encodeURIComponent(promotionId);
    return this.bffHttp.get<PromotionDto>(
      `api/v1/pricing/promotions/${encodedId}`,
    );
  }

  createPromotion(request: CreatePromotionRequest): Observable<PromotionDto> {
    return this.bffHttp.post<PromotionDto, CreatePromotionRequest>(
      'api/v1/pricing/promotions',
      request,
    );
  }

  updatePromotion(
    promotionId: string,
    request: UpdatePromotionRequest,
  ): Observable<PromotionDto> {
    const encodedId = encodeURIComponent(promotionId);
    return this.bffHttp.put<PromotionDto, UpdatePromotionRequest>(
      `api/v1/pricing/promotions/${encodedId}`,
      request,
    );
  }

  activatePromotion(promotionId: string): Observable<PromotionDto> {
    const encodedId = encodeURIComponent(promotionId);
    return this.bffHttp.post<PromotionDto>(
      `api/v1/pricing/promotions/${encodedId}/activate`,
      {},
    );
  }

  deactivatePromotion(promotionId: string): Observable<PromotionDto> {
    const encodedId = encodeURIComponent(promotionId);
    return this.bffHttp.post<PromotionDto>(
      `api/v1/pricing/promotions/${encodedId}/deactivate`,
      {},
    );
  }

  listCampaigns(
    params?: ListCampaignsParams,
  ): Observable<readonly PlatformCampaignDto[]> {
    return this.bffHttp.get<readonly PlatformCampaignDto[]>(
      'api/v1/pricing/campaigns',
      this.buildListParams(params),
    );
  }

  optInCampaign(
    campaignId: string,
    request: OptInPlatformCampaignRequest,
  ): Observable<PromotionDto> {
    const encodedId = encodeURIComponent(campaignId);
    return this.bffHttp.post<PromotionDto, OptInPlatformCampaignRequest>(
      `api/v1/pricing/campaigns/${encodedId}/opt-in`,
      request,
    );
  }

  listCoupons(params?: ListCouponsParams): Observable<readonly CouponDto[]> {
    return this.bffHttp.get<readonly CouponDto[]>(
      'api/v1/pricing/coupons',
      this.buildListParams(params),
    );
  }

  getCoupon(couponId: string): Observable<CouponDto> {
    const encodedId = encodeURIComponent(couponId);
    return this.bffHttp.get<CouponDto>(`api/v1/pricing/coupons/${encodedId}`);
  }

  createCoupon(request: CreateCouponRequest): Observable<CouponDto> {
    return this.bffHttp.post<CouponDto, CreateCouponRequest>(
      'api/v1/pricing/coupons',
      request,
    );
  }

  updateCoupon(
    couponId: string,
    request: UpdateCouponRequest,
  ): Observable<CouponDto> {
    const encodedId = encodeURIComponent(couponId);
    return this.bffHttp.put<CouponDto, UpdateCouponRequest>(
      `api/v1/pricing/coupons/${encodedId}`,
      request,
    );
  }

  activateCoupon(couponId: string): Observable<CouponDto> {
    const encodedId = encodeURIComponent(couponId);
    return this.bffHttp.post<CouponDto>(
      `api/v1/pricing/coupons/${encodedId}/activate`,
      {},
    );
  }

  deactivateCoupon(couponId: string): Observable<CouponDto> {
    const encodedId = encodeURIComponent(couponId);
    return this.bffHttp.post<CouponDto>(
      `api/v1/pricing/coupons/${encodedId}/deactivate`,
      {},
    );
  }

  private buildListParams(params?: {
    readonly storeId?: string;
    readonly activeOnly?: boolean;
    readonly limit?: number;
  }): HttpParams {
    let httpParams = new HttpParams();
    if (params?.storeId) {
      httpParams = httpParams.set('storeId', params.storeId);
    }
    if (params?.activeOnly !== undefined) {
      httpParams = httpParams.set('activeOnly', String(params.activeOnly));
    }
    if (params?.limit !== undefined) {
      httpParams = httpParams.set('limit', String(params.limit));
    }
    return httpParams;
  }
}
