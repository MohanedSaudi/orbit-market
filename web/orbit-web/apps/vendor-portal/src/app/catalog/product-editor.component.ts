import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  OnInit,
  signal,
} from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import {
  AttributeDefinitionDto,
  CatalogAuthoringApiClient,
  CategoryTreeNodeDto,
  extractProblemDetails,
} from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { switchMap } from 'rxjs';
import {
  CatalogTranslationKey,
  translateCatalog,
} from './catalog.translations';

export interface EditableVariant {
  readonly variantId: string | null;
  readonly sku: string;
  readonly titleAr: string;
  readonly titleEn: string;
  readonly attributes: Readonly<Record<string, string>>;
}

function flattenCategories(
  nodes: readonly CategoryTreeNodeDto[],
): readonly CategoryTreeNodeDto[] {
  const result: CategoryTreeNodeDto[] = [];
  for (const node of nodes) {
    if (node.isActive) {
      result.push(node);
    }
    if (node.children.length > 0) {
      result.push(...flattenCategories(node.children));
    }
  }
  return result;
}

@Component({
  selector: 'orbit-product-editor',
  standalone: true,
  templateUrl: './product-editor.component.html',
  styleUrl: './product-editor.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ProductEditorComponent implements OnInit {
  private readonly catalogApi = inject(CatalogAuthoringApiClient);
  private readonly localeService = inject(LocaleService);
  private readonly route = inject(ActivatedRoute, { optional: true });

  readonly storeId = input<string>('');
  readonly productId = input<string | null>(null);
  readonly manualStoreId = signal<string>('');
  private readonly routeStoreId = signal<string>('');
  private readonly routeProductId = signal<string | null>(null);

  readonly effectiveStoreId = computed(
    () =>
      this.storeId().trim() ||
      this.routeStoreId().trim() ||
      this.manualStoreId().trim(),
  );

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;

  readonly categories = signal<readonly CategoryTreeNodeDto[]>([]);
  readonly savedProductId = signal<string | null>(null);
  readonly status = signal<string>('Draft');

  readonly selectedCategoryId = signal<string>('');
  readonly titleAr = signal<string>('');
  readonly titleEn = signal<string>('');
  readonly slug = signal<string>('');
  readonly brand = signal<string>('');
  readonly descriptionAr = signal<string>('');
  readonly descriptionEn = signal<string>('');
  readonly attributes = signal<Readonly<Record<string, string>>>({});
  readonly variants = signal<readonly EditableVariant[]>([]);

  readonly saving = signal<boolean>(false);
  readonly submitting = signal<boolean>(false);
  readonly statusMessage = signal<string | null>(null);
  readonly formError = signal<string | null>(null);
  readonly fieldErrors = signal<Readonly<Record<string, readonly string[]>>>(
    {},
  );

  readonly selectedCategory = computed(
    () =>
      this.categories().find((c) => c.id === this.selectedCategoryId()) ?? null,
  );

  readonly attributeDefinitions = computed<readonly AttributeDefinitionDto[]>(
    () => this.selectedCategory()?.attributeTemplate.definitions ?? [],
  );

  readonly duplicateSkuIndices = computed<ReadonlySet<number>>(() => {
    const seen = new Map<string, number[]>();
    const list = this.variants();
    list.forEach((v, idx) => {
      const normalized = v.sku.trim().toUpperCase();
      if (!normalized) {
        return;
      }
      const indices = seen.get(normalized) ?? [];
      indices.push(idx);
      seen.set(normalized, indices);
    });

    const duplicates = new Set<number>();
    for (const indices of seen.values()) {
      if (indices.length > 1) {
        for (const idx of indices) {
          duplicates.add(idx);
        }
      }
    }
    return duplicates;
  });

  readonly hasDuplicateSkus = computed(
    () => this.duplicateSkuIndices().size > 0,
  );

  ngOnInit(): void {
    this.catalogApi.getCategoryTree(false).subscribe({
      next: (res) => {
        this.categories.set(flattenCategories(res.categories));
      },
      error: (err: unknown) => {
        const problem = extractProblemDetails(err);
        this.formError.set(problem?.detail ?? this.t('catalog.genericError'));
      },
    });

    const routeParams = this.route?.snapshot.paramMap;
    const queryParams = this.route?.snapshot.queryParamMap;
    const fallbackStoreId =
      routeParams?.get('storeId')?.trim() ||
      queryParams?.get('storeId')?.trim() ||
      '';
    if (fallbackStoreId) {
      this.routeStoreId.set(fallbackStoreId);
    }
    const fallbackProductId = routeParams?.get('productId')?.trim() || null;
    if (fallbackProductId) {
      this.routeProductId.set(fallbackProductId);
    }

    const initialProductId = this.productId()?.trim() || this.routeProductId();
    if (initialProductId) {
      this.savedProductId.set(initialProductId);
      this.catalogApi.getProduct(initialProductId).subscribe({
        next: ({ product }) => {
          this.selectedCategoryId.set(product.categoryId);
          this.titleAr.set(product.title.ar);
          this.titleEn.set(product.title.en);
          this.slug.set(product.slug);
          this.brand.set(product.brand ?? '');
          this.descriptionAr.set(product.description?.ar ?? '');
          this.descriptionEn.set(product.description?.en ?? '');
          this.status.set(product.status);
          this.attributes.set(product.attributes);
          this.variants.set(
            product.variants.map((v) => ({
              variantId: v.variantId,
              sku: v.sku,
              titleAr: v.title.ar,
              titleEn: v.title.en,
              attributes: v.attributes,
            })),
          );
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.formError.set(problem?.detail ?? this.t('catalog.genericError'));
        },
      });
    }
  }

  t(key: CatalogTranslationKey): string {
    return translateCatalog(this.locale(), key);
  }

  categoryLabel(category: CategoryTreeNodeDto): string {
    return this.isRtl() ? category.name.ar : category.name.en;
  }

  attributeLabel(definition: AttributeDefinitionDto): string {
    return this.isRtl() ? definition.label.ar : definition.label.en;
  }

  statusLabel(): string {
    const key = `catalog.status.${this.status()}` as CatalogTranslationKey;
    return translateCatalog(this.locale(), key) ?? this.status();
  }

  attributeInputType(definition: AttributeDefinitionDto): string {
    const normalized = definition.dataType.toLowerCase();
    if (
      normalized === 'number' ||
      normalized === 'decimal' ||
      normalized === 'integer'
    ) {
      return 'number';
    }
    return 'text';
  }

  attributeValue(key: string): string {
    return this.attributes()[key] ?? '';
  }

  errorsFor(fieldKey: string): readonly string[] {
    return this.fieldErrors()[fieldKey] ?? [];
  }

  onCategoryChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    this.selectedCategoryId.set(select.value);
    this.clearFieldError('categoryId');
  }

  onTextSignalInput(
    targetSignal: ReturnType<typeof signal<string>>,
    fieldKey: string,
    event: Event,
  ): void {
    const inputEl = event.target as HTMLInputElement | HTMLTextAreaElement;
    targetSignal.set(inputEl.value);
    this.clearFieldError(fieldKey);
  }

  onAttributeChange(key: string, event: Event): void {
    const target = event.target as HTMLInputElement | HTMLSelectElement;
    const value = target.value;
    this.attributes.update((current) => {
      const next = { ...current };
      if (value === '') {
        delete next[key];
      } else {
        next[key] = value;
      }
      return next;
    });
    this.clearFieldError(`attributes.${key}`);
  }

  addVariant(): void {
    this.variants.update((current) => [
      ...current,
      {
        variantId: null,
        sku: '',
        titleAr: '',
        titleEn: '',
        attributes: {},
      },
    ]);
    this.clearFieldError('variants');
  }

  removeVariant(index: number): void {
    this.variants.update((current) =>
      current.filter((_, idx) => idx !== index),
    );
    this.clearFieldError('variants');
  }

  onVariantFieldInput(
    index: number,
    field: 'sku' | 'titleAr' | 'titleEn',
    event: Event,
  ): void {
    const inputEl = event.target as HTMLInputElement;
    const value = inputEl.value;
    this.variants.update((current) =>
      current.map((variant, idx) =>
        idx === index ? { ...variant, [field]: value } : variant,
      ),
    );
    this.clearFieldError('variants');
  }

  saveDraft(): void {
    if (this.saving() || this.submitting()) {
      return;
    }

    this.formError.set(null);
    this.statusMessage.set(null);
    this.fieldErrors.set({});

    if (this.hasDuplicateSkus()) {
      this.formError.set(this.t('catalog.duplicateSkuError'));
      return;
    }

    this.saving.set(true);
    const existingId = this.savedProductId();
    if (!existingId) {
      const resolvedStoreId = this.effectiveStoreId();
      if (!resolvedStoreId) {
        this.saving.set(false);
        this.fieldErrors.set({ storeId: [this.t('catalog.storeIdRequired')] });
        this.formError.set(this.t('catalog.storeIdRequired'));
        return;
      }
      this.catalogApi
        .createProductDraft(resolvedStoreId, this.buildCreateRequest())
        .subscribe({
          next: (product) => {
            this.savedProductId.set(product.productId);
            this.status.set(product.status);
            this.statusMessage.set(this.t('catalog.savedNotice'));
            this.saving.set(false);
          },
          error: (err: unknown) => {
            this.handleError(err);
            this.saving.set(false);
          },
        });
      return;
    }

    this.catalogApi
      .updateProduct(existingId, this.buildUpdateRequest())
      .subscribe({
        next: () => {
          this.statusMessage.set(this.t('catalog.savedNotice'));
          this.saving.set(false);
        },
        error: (err: unknown) => {
          this.handleError(err);
          this.saving.set(false);
        },
      });
  }

  submitForModeration(event: Event): void {
    event.preventDefault();
    if (this.saving() || this.submitting()) {
      return;
    }

    this.formError.set(null);
    this.statusMessage.set(null);
    this.fieldErrors.set({});

    if (this.hasDuplicateSkus()) {
      this.formError.set(this.t('catalog.duplicateSkuError'));
      return;
    }

    const existingId = this.savedProductId();
    const resolvedStoreId = this.effectiveStoreId();
    if (!existingId && !resolvedStoreId) {
      this.fieldErrors.set({ storeId: [this.t('catalog.storeIdRequired')] });
      this.formError.set(this.t('catalog.storeIdRequired'));
      return;
    }

    this.submitting.set(true);

    const submitFlow$ = existingId
      ? this.catalogApi
          .updateProduct(existingId, this.buildUpdateRequest())
          .pipe(switchMap(() => this.catalogApi.submitProduct(existingId)))
      : this.catalogApi
          .createProductDraft(resolvedStoreId, this.buildCreateRequest())
          .pipe(
            switchMap((product) => {
              this.savedProductId.set(product.productId);
              this.status.set(product.status);
              return this.catalogApi.submitProduct(product.productId);
            }),
          );

    submitFlow$.subscribe({
      next: () => {
        this.status.set('Submitted');
        this.statusMessage.set(this.t('catalog.submittedNotice'));
        this.submitting.set(false);
      },
      error: (err: unknown) => {
        this.handleError(err);
        this.submitting.set(false);
      },
    });
  }

  private buildCreateRequest() {
    return {
      categoryId: this.selectedCategoryId(),
      titleAr: this.titleAr().trim() || null,
      titleEn: this.titleEn().trim() || null,
      slug: this.slug().trim(),
      descriptionAr: this.descriptionAr().trim() || null,
      descriptionEn: this.descriptionEn().trim() || null,
      brand: this.brand().trim() || null,
      attributes: this.attributes(),
      variants: this.variants().map((v) => ({
        sku: v.sku.trim(),
        titleAr: v.titleAr.trim(),
        titleEn: v.titleEn.trim(),
        attributes: v.attributes,
      })),
    };
  }

  private buildUpdateRequest() {
    return {
      categoryId: this.selectedCategoryId(),
      titleAr: this.titleAr().trim() || null,
      titleEn: this.titleEn().trim() || null,
      slug: this.slug().trim(),
      descriptionAr: this.descriptionAr().trim() || null,
      descriptionEn: this.descriptionEn().trim() || null,
      brand: this.brand().trim() || null,
      attributes: this.attributes(),
      variants: this.variants().map((v) => ({
        variantId: v.variantId,
        sku: v.sku.trim(),
        titleAr: v.titleAr.trim(),
        titleEn: v.titleEn.trim(),
        attributes: v.attributes,
      })),
    };
  }

  private handleError(err: unknown): void {
    const problem = extractProblemDetails(err);
    if (problem?.errors) {
      this.fieldErrors.set(problem.errors);
      this.formError.set(
        problem.detail ?? problem.title ?? this.t('catalog.validationSummary'),
      );
      return;
    }

    this.formError.set(
      problem?.detail ?? problem?.title ?? this.t('catalog.genericError'),
    );
  }

  private clearFieldError(fieldKey: string): void {
    this.fieldErrors.update((current) => {
      if (!(fieldKey in current)) {
        return current;
      }
      const next = { ...current };
      delete next[fieldKey];
      return next;
    });
  }
}
