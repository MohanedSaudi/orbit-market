export interface LocalizedTextDto {
  readonly ar: string;
  readonly en: string;
}

export interface VendorProductListItemDto {
  readonly productId: string;
  readonly storeId: string;
  readonly categoryId: string;
  readonly title: LocalizedTextDto;
  readonly slug: string;
  readonly brand: string | null;
  readonly status: string;
  readonly variantCount: number;
  readonly createdAt: string;
  readonly updatedAt: string;
}

export interface ListVendorProductsResponse {
  readonly items: readonly VendorProductListItemDto[];
  readonly nextCursorCreatedAt: string | null;
  readonly nextCursorId: string | null;
  readonly hasMore: boolean;
}

export interface ListStoreProductsParams {
  readonly status?: string;
  readonly limit?: number;
  readonly cursorCreatedAt?: string;
  readonly cursorId?: string;
}

export interface RejectProductRequest {
  readonly reason: string;
}
