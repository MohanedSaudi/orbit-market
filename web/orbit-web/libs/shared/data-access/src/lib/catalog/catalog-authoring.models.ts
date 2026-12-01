import { LocalizedTextDto } from './catalog-moderation.models';

export interface AttributeDefinitionDto {
  readonly key: string;
  readonly label: LocalizedTextDto;
  readonly dataType: string;
  readonly isRequired: boolean;
  readonly allowedValues: readonly string[];
}

export interface AttributeTemplateDto {
  readonly definitions: readonly AttributeDefinitionDto[];
}

export interface CategoryTreeNodeDto {
  readonly id: string;
  readonly name: LocalizedTextDto;
  readonly slug: string;
  readonly parentId: string | null;
  readonly isActive: boolean;
  readonly attributeTemplate: AttributeTemplateDto;
  readonly children: readonly CategoryTreeNodeDto[];
}

export interface GetCategoryTreeResponse {
  readonly categories: readonly CategoryTreeNodeDto[];
}

export interface ProductMediaDto {
  readonly id: string;
  readonly storageKey: string;
  readonly contentType: string;
  readonly altText: string | null;
  readonly displayOrder: number;
  readonly isPrimary: boolean;
}

export interface VariantSummaryDto {
  readonly variantId: string;
  readonly productId: string;
  readonly storeId: string;
  readonly sku: string;
  readonly title: LocalizedTextDto;
  readonly attributes: Readonly<Record<string, string>>;
  readonly isActive: boolean;
}

export interface ProductSummaryDto {
  readonly productId: string;
  readonly storeId: string;
  readonly categoryId: string;
  readonly title: LocalizedTextDto;
  readonly description: LocalizedTextDto | null;
  readonly slug: string;
  readonly brand: string | null;
  readonly status: string;
  readonly attributes: Readonly<Record<string, string>>;
  readonly variants: readonly VariantSummaryDto[];
  readonly media: readonly ProductMediaDto[];
}

export interface GetProductResponse {
  readonly product: ProductSummaryDto;
}

export interface ProductVariantRequestDto {
  readonly sku: string;
  readonly titleAr: string;
  readonly titleEn: string;
  readonly attributes: Readonly<Record<string, string>> | null;
}

export interface ProductVariantUpdateRequestDto {
  readonly variantId: string | null;
  readonly sku: string;
  readonly titleAr: string;
  readonly titleEn: string;
  readonly attributes: Readonly<Record<string, string>> | null;
}

export interface CreateProductDraftRequest {
  readonly categoryId: string;
  readonly titleAr: string | null;
  readonly titleEn: string | null;
  readonly slug: string;
  readonly descriptionAr: string | null;
  readonly descriptionEn: string | null;
  readonly brand: string | null;
  readonly attributes: Readonly<Record<string, string>> | null;
  readonly variants: readonly ProductVariantRequestDto[] | null;
}

export interface UpdateProductRequest {
  readonly categoryId: string;
  readonly titleAr: string | null;
  readonly titleEn: string | null;
  readonly slug: string;
  readonly descriptionAr: string | null;
  readonly descriptionEn: string | null;
  readonly brand: string | null;
  readonly attributes: Readonly<Record<string, string>> | null;
  readonly variants: readonly ProductVariantUpdateRequestDto[] | null;
}
