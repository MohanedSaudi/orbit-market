import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  AdWalletOverviewResponse,
  BookPlacementRequest,
  BookPlacementResponse,
  CampaignPerformanceDto,
  CancelPlacementRequest,
  CancelPlacementResponse,
  CreateCampaignRequest,
  PlacementCalendarResponse,
  PlacementSlotDto,
  TopUpAdWalletRequest,
  TopUpAdWalletResponse,
  TransferFromSalesBalanceRequest,
  TransferFromSalesBalanceResponse,
  UpdateCampaignControlsRequest,
  UpdateCampaignStatusRequest,
} from './ads.models';

export function createIdempotencyKey(): string {
  if (
    typeof globalThis.crypto !== 'undefined' &&
    typeof globalThis.crypto.randomUUID === 'function'
  ) {
    return globalThis.crypto.randomUUID();
  }
  return `ads-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
}

@Injectable({ providedIn: 'root' })
export class AdsApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  getWallet(storeId: string): Observable<AdWalletOverviewResponse> {
    return this.bffHttp.get<AdWalletOverviewResponse>(
      `api/v1/ads/stores/${encodeURIComponent(storeId.trim())}/wallet`,
    );
  }

  topUpWallet(
    storeId: string,
    request: TopUpAdWalletRequest,
    idempotencyKey = createIdempotencyKey(),
  ): Observable<TopUpAdWalletResponse> {
    return this.bffHttp.post<TopUpAdWalletResponse, TopUpAdWalletRequest>(
      `api/v1/ads/stores/${encodeURIComponent(storeId.trim())}/wallet/top-ups`,
      request,
      { headers: { 'Idempotency-Key': idempotencyKey } },
    );
  }

  transferFromSalesBalance(
    storeId: string,
    request: TransferFromSalesBalanceRequest,
    idempotencyKey = createIdempotencyKey(),
  ): Observable<TransferFromSalesBalanceResponse> {
    return this.bffHttp.post<
      TransferFromSalesBalanceResponse,
      TransferFromSalesBalanceRequest
    >(
      `api/v1/ads/stores/${encodeURIComponent(storeId.trim())}/wallet/transfers`,
      request,
      { headers: { 'Idempotency-Key': idempotencyKey } },
    );
  }

  getPlacementSlots(): Observable<readonly PlacementSlotDto[]> {
    return this.bffHttp.get<readonly PlacementSlotDto[]>(
      'api/v1/ads/placement-slots',
    );
  }

  getPlacementCalendar(
    storeId: string,
    slotId: string,
    fromIso: string,
    toIso: string,
  ): Observable<PlacementCalendarResponse> {
    const params = new HttpParams()
      .set('slotId', slotId)
      .set('from', fromIso)
      .set('to', toIso);
    return this.bffHttp.get<PlacementCalendarResponse>(
      `api/v1/ads/stores/${encodeURIComponent(storeId.trim())}/placements/calendar`,
      params,
    );
  }

  bookPlacement(
    storeId: string,
    request: BookPlacementRequest,
    idempotencyKey = createIdempotencyKey(),
  ): Observable<BookPlacementResponse> {
    return this.bffHttp.post<BookPlacementResponse, BookPlacementRequest>(
      `api/v1/ads/stores/${encodeURIComponent(storeId.trim())}/placements/bookings`,
      request,
      { headers: { 'Idempotency-Key': idempotencyKey } },
    );
  }

  cancelBooking(
    storeId: string,
    bookingId: string,
    request: CancelPlacementRequest,
  ): Observable<CancelPlacementResponse> {
    return this.bffHttp.post<CancelPlacementResponse, CancelPlacementRequest>(
      `api/v1/ads/stores/${encodeURIComponent(storeId.trim())}/placements/bookings/${encodeURIComponent(bookingId.trim())}/cancel`,
      request,
    );
  }

  getCampaigns(storeId: string): Observable<readonly CampaignPerformanceDto[]> {
    return this.bffHttp.get<readonly CampaignPerformanceDto[]>(
      `api/v1/ads/stores/${encodeURIComponent(storeId.trim())}/campaigns`,
    );
  }

  createCampaign(
    storeId: string,
    request: CreateCampaignRequest,
  ): Observable<CampaignPerformanceDto> {
    return this.bffHttp.post<CampaignPerformanceDto, CreateCampaignRequest>(
      `api/v1/ads/stores/${encodeURIComponent(storeId.trim())}/campaigns`,
      request,
    );
  }

  updateCampaignControls(
    storeId: string,
    campaignId: string,
    request: UpdateCampaignControlsRequest,
  ): Observable<CampaignPerformanceDto> {
    return this.bffHttp.put<
      CampaignPerformanceDto,
      UpdateCampaignControlsRequest
    >(
      `api/v1/ads/stores/${encodeURIComponent(storeId.trim())}/campaigns/${encodeURIComponent(campaignId.trim())}/controls`,
      request,
    );
  }

  updateCampaignStatus(
    storeId: string,
    campaignId: string,
    request: UpdateCampaignStatusRequest,
  ): Observable<CampaignPerformanceDto> {
    return this.bffHttp.post<
      CampaignPerformanceDto,
      UpdateCampaignStatusRequest
    >(
      `api/v1/ads/stores/${encodeURIComponent(storeId.trim())}/campaigns/${encodeURIComponent(campaignId.trim())}/status`,
      request,
    );
  }
}
