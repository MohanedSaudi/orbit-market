export interface StockItemDto {
  readonly stockItemId: string;
  readonly storeId: string;
  readonly skuId: string;
  readonly warehouseId: string;
  readonly skuCode: string;
  readonly onHand: number;
  readonly reserved: number;
  readonly available: number;
  readonly lowStockThreshold: number;
  readonly isActive: boolean;
  readonly updatedAt: string;
}

export interface AdjustStockRequest {
  readonly delta: number;
  readonly reason: string;
  readonly reference: string | null;
}

export interface SkuPriceDto {
  readonly priceEntryId: string;
  readonly priceListId: string;
  readonly storeId: string;
  readonly skuId: string;
  readonly skuCode: string;
  readonly unitPriceMinorUnits: number;
  readonly currencyCode: string;
  readonly taxRate: number;
  readonly isPriced: boolean;
  readonly updatedAt: string;
}

export interface SetPriceRequest {
  readonly unitPriceMinorUnits: number;
  readonly currencyCode: string;
  readonly effectiveFrom: string | null;
  readonly effectiveTo: string | null;
}
