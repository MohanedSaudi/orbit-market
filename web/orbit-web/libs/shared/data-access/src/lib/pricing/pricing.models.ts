export type PromotionDiscountKind =
  | 'Percentage'
  | 'FixedAmount'
  | 'BuyXGetY'
  | 'MultiBuy'
  | 'Threshold'
  | 'FreeShipping';

export type PromotionStage = 'Item' | 'Basket' | 'Shipping';

export type PromotionStackingGroup = 'Exclusive' | 'Stackable';

export type DiscountFunding = 'Vendor';

export type CouponDiscountKind = 'Percentage' | 'FixedAmount';

export interface PromotionRuleDto {
  readonly discountKind: PromotionDiscountKind;
  readonly percentage: number;
  readonly amountMinorUnits: number | null;
  readonly maxDiscountMinorUnits: number | null;
  readonly minimumBasketMinorUnits: number | null;
  readonly buyQuantity: number | null;
  readonly getQuantity: number | null;
  readonly currencyCode: string;
  readonly funding: DiscountFunding | string;
  readonly targetSkuIds: readonly string[];
}

export interface PromotionDto {
  readonly promotionId: string;
  readonly storeId: string;
  readonly campaignId: string | null;
  readonly name: string;
  readonly stage: PromotionStage | string;
  readonly stackingGroup: PromotionStackingGroup | string;
  readonly priority: number;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly totalBudgetMinorUnits: number | null;
  readonly spentBudgetMinorUnits: number;
  readonly budgetCurrencyCode: string;
  readonly allowsCouponStacking: boolean;
  readonly isActive: boolean;
  readonly expiredAt: string | null;
  readonly rule: PromotionRuleDto;
  readonly createdAt: string;
  readonly updatedAt: string;
}

export interface PlatformCampaignDto {
  readonly campaignId: string;
  readonly name: string;
  readonly description: string | null;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly isActive: boolean;
  readonly funding: string;
  readonly createdAt: string;
  readonly updatedAt: string;
}

export interface CouponDto {
  readonly couponId: string;
  readonly storeId: string;
  readonly code: string;
  readonly discountKind: CouponDiscountKind | string;
  readonly percentage: number;
  readonly fixedAmountMinorUnits: number | null;
  readonly maxDiscountMinorUnits: number | null;
  readonly minimumBasketMinorUnits: number | null;
  readonly currencyCode: string;
  readonly globalCap: number | null;
  readonly perUserLimit: number;
  readonly usedCount: number;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly isStackable: boolean;
  readonly allowFlashSaleItems: boolean;
  readonly isActive: boolean;
  readonly createdAt: string;
  readonly updatedAt: string;
}

export interface CreatePromotionRequest {
  readonly storeId: string;
  readonly name: string;
  readonly stage: PromotionStage;
  readonly stackingGroup: PromotionStackingGroup;
  readonly priority: number;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly totalBudgetMinorUnits: number | null;
  readonly budgetCurrencyCode: string;
  readonly allowsCouponStacking: boolean;
  readonly rule: PromotionRuleDto;
}

export interface UpdatePromotionRequest {
  readonly name: string;
  readonly stage: PromotionStage;
  readonly stackingGroup: PromotionStackingGroup;
  readonly priority: number;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly totalBudgetMinorUnits: number | null;
  readonly budgetCurrencyCode: string;
  readonly allowsCouponStacking: boolean;
  readonly rule: PromotionRuleDto;
}

export interface OptInPlatformCampaignRequest {
  readonly storeId: string;
  readonly name: string;
  readonly stage: PromotionStage;
  readonly stackingGroup: PromotionStackingGroup;
  readonly priority: number;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly totalBudgetMinorUnits: number | null;
  readonly budgetCurrencyCode: string;
  readonly allowsCouponStacking: boolean;
  readonly rule: PromotionRuleDto;
}

export interface CreateCouponRequest {
  readonly storeId: string;
  readonly code: string;
  readonly discountKind: CouponDiscountKind;
  readonly percentage: number;
  readonly fixedAmountMinorUnits: number | null;
  readonly maxDiscountMinorUnits: number | null;
  readonly minimumBasketMinorUnits: number | null;
  readonly currencyCode: string;
  readonly globalCap: number | null;
  readonly perUserLimit: number;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly isStackable: boolean;
  readonly allowFlashSaleItems: boolean;
}

export interface UpdateCouponRequest {
  readonly percentage: number;
  readonly fixedAmountMinorUnits: number | null;
  readonly maxDiscountMinorUnits: number | null;
  readonly minimumBasketMinorUnits: number | null;
  readonly currencyCode: string;
  readonly globalCap: number | null;
  readonly perUserLimit: number;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly isStackable: boolean;
  readonly allowFlashSaleItems: boolean;
}

export interface ListPromotionsParams {
  readonly storeId?: string;
  readonly activeOnly?: boolean;
  readonly limit?: number;
}

export interface ListCouponsParams {
  readonly storeId?: string;
  readonly activeOnly?: boolean;
  readonly limit?: number;
}

export interface ListCampaignsParams {
  readonly activeOnly?: boolean;
  readonly limit?: number;
}
