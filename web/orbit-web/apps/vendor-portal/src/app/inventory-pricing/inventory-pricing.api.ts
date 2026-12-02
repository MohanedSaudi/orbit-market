import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { Observable } from 'rxjs';
import {
  AdjustStockRequest,
  SetPriceRequest,
  SkuPriceDto,
  StockItemDto,
} from './inventory-pricing.models';

@Injectable({ providedIn: 'root' })
export class InventoryPricingApiClient {
  private readonly bffHttp = inject(BffHttpClient);

  adjustStock(
    stockItemId: string,
    request: AdjustStockRequest,
  ): Observable<StockItemDto> {
    const encodedId = encodeURIComponent(stockItemId.trim());
    return this.bffHttp.post<StockItemDto, AdjustStockRequest>(
      `api/v1/inventory/stock-items/${encodedId}/adjustments`,
      request,
    );
  }

  getSkuPrice(skuId: string): Observable<SkuPriceDto> {
    const encodedId = encodeURIComponent(skuId.trim());
    return this.bffHttp.get<SkuPriceDto>(`api/v1/pricing/skus/${encodedId}`);
  }

  setSkuPrice(
    skuId: string,
    request: SetPriceRequest,
  ): Observable<SkuPriceDto> {
    const encodedId = encodeURIComponent(skuId.trim());
    return this.bffHttp.put<SkuPriceDto, SetPriceRequest>(
      `api/v1/pricing/skus/${encodedId}/price`,
      request,
    );
  }
}
