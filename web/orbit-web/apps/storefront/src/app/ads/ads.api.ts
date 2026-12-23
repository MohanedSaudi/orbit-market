import { HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  AdSlotCode,
  PlacementBookingDto,
  RecordAdClickRequest,
  RecordAdClickResponse,
  SponsoredSlotDto,
  SponsoredSlotsQueryParams,
} from './ads.models';

@Injectable({ providedIn: 'root' })
export class StorefrontAdsApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  recordClick(clickToken: string): Observable<RecordAdClickResponse> {
    const body: RecordAdClickRequest = { clickToken: clickToken.trim() };
    return this.bffHttp.post<RecordAdClickResponse, RecordAdClickRequest>(
      'api/v1/ads/clicks',
      body,
    );
  }

  getActivePlacements(
    slotCode: AdSlotCode,
  ): Observable<readonly PlacementBookingDto[]> {
    const params = new HttpParams().set('slotCode', slotCode.trim());
    return this.bffHttp.get<readonly PlacementBookingDto[]>(
      'api/v1/ads/placements',
      params,
    );
  }

  getSponsoredSlots(
    query: SponsoredSlotsQueryParams = {},
  ): Observable<readonly SponsoredSlotDto[]> {
    let params = new HttpParams();
    if (query.q?.trim()) {
      params = params.set('q', query.q.trim());
    }
    if (query.categoryId?.trim()) {
      params = params.set('categoryId', query.categoryId.trim());
    }
    if (query.maxSlots !== undefined && query.maxSlots > 0) {
      params = params.set('maxSlots', String(query.maxSlots));
    }

    return this.bffHttp.get<readonly SponsoredSlotDto[]>(
      'api/v1/ads/sponsored-slots',
      params,
    );
  }
}
