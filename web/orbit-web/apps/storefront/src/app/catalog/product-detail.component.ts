import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  OnInit,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  extractProblemDetails,
  PricingService,
  ProblemDetailsResponse,
  PromotionDto,
} from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { catchError, of } from 'rxjs';
import { CartStore } from '../cart/cart.store';
import { CatalogStorefrontApiClient } from './catalog.api';
import { ListingPromoBadgeComponent } from './listing-promo-badge.component';
import {
  flattenProblemErrors,
  formatMinorPrice,
  ListingDetailsDto,
  ListingVariantDetailsDto,
  pickLocalizedText,
  pickStoreName,
} from './catalog.models';
import {
  CatalogTranslationKey,
  translateCatalog,
} from './catalog.translations';

@Component({
  selector: 'orbit-product-detail',
  imports: [RouterLink, ListingPromoBadgeComponent],
  templateUrl: './product-detail.component.html',
  styleUrl: './product-detail.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ProductDetailComponent implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly catalogApi = inject(CatalogStorefrontApiClient);
  private readonly pricingService = inject(PricingService);
  private readonly cartStore = inject(CartStore);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly activeListingId = signal<string | null>(null);
  protected readonly listing = signal<ListingDetailsDto | null>(null);
  protected readonly activePromotions = signal<readonly PromotionDto[]>([]);
  protected readonly activePromotion = computed<PromotionDto | null>(() => {
    const current = this.listing();
    if (!current) {
      return null;
    }
    return (
      this.activePromotions().find(
        (promo) => promo.storeId === current.storeId,
      ) ?? null
    );
  });
  protected readonly selectedVariantId = signal<string | null>(null);
  protected readonly loading = signal(true);
  protected readonly problem = signal<ProblemDetailsResponse | null>(null);
  protected readonly hasLoadError = signal(false);
  protected readonly addToCartSuccess = signal(false);
  protected readonly addToCartError = signal<string | null>(null);

  protected readonly selectedVariant =
    computed<ListingVariantDetailsDto | null>(() => {
      const current = this.listing();
      if (!current || current.variants.length === 0) {
        return null;
      }

      const chosenId = this.selectedVariantId();
      if (chosenId) {
        const match = current.variants.find((v) => v.variantId === chosenId);
        if (match) {
          return match;
        }
      }

      return (
        current.variants.find((v) => v.isActive && v.inStock) ??
        current.variants.find((v) => v.isActive) ??
        current.variants[0]
      );
    });

  protected readonly effectivePrice = computed<string | null>(() => {
    const current = this.listing();
    if (!current) {
      return null;
    }

    const variant = this.selectedVariant();
    const amountMinor = variant?.displayPriceMinor ?? current.minPriceMinor;
    const currency = variant?.currency || current.currency;
    return formatMinorPrice(amountMinor, currency, this.localeService.locale());
  });

  protected readonly effectiveInStock = computed<boolean>(() => {
    const current = this.listing();
    if (!current) {
      return false;
    }

    const variant = this.selectedVariant();
    return variant ? variant.inStock : current.inStock;
  });

  protected readonly effectiveAvailableQuantity = computed<number>(() => {
    const current = this.listing();
    if (!current) {
      return 0;
    }

    const variant = this.selectedVariant();
    return variant ? variant.availableQuantity : current.totalAvailableQuantity;
  });

  protected readonly mergedAttributes = computed<readonly [string, string][]>(
    () => {
      const current = this.listing();
      if (!current) {
        return [];
      }

      const variantAttrs = this.selectedVariant()?.attributes ?? {};
      return Object.entries({ ...current.attributes, ...variantAttrs });
    },
  );

  protected readonly problemFieldErrors = computed(() =>
    flattenProblemErrors(this.problem()),
  );

  protected readonly addingToCart = computed(() => {
    const variant = this.selectedVariant();
    return (
      variant !== null && this.cartStore.mutatingSkuId() === variant.variantId
    );
  });

  protected readonly canAddToCart = computed(() => {
    const current = this.listing();
    const variant = this.selectedVariant();
    return Boolean(
      current &&
        variant &&
        variant.isActive &&
        variant.inStock &&
        this.effectivePrice() !== null &&
        !this.addingToCart(),
    );
  });

  ngOnInit(): void {
    this.loadActivePromotions();
    this.route.paramMap
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((params) => {
        const listingId = params.get('listingId');
        this.activeListingId.set(listingId);
        if (listingId) {
          this.loadListing(listingId);
        } else {
          this.loading.set(false);
          this.hasLoadError.set(true);
        }
      });
  }

  protected t(key: CatalogTranslationKey): string {
    return translateCatalog(this.localeService.locale(), key);
  }

  protected listingTitle(detail: ListingDetailsDto): string {
    return pickLocalizedText(detail.title, this.localeService.locale());
  }

  protected listingDescription(detail: ListingDetailsDto): string {
    return pickLocalizedText(detail.description, this.localeService.locale());
  }

  protected categoryLabel(detail: ListingDetailsDto): string {
    return pickLocalizedText(detail.categoryName, this.localeService.locale());
  }

  protected storeLabel(detail: ListingDetailsDto): string {
    return pickStoreName(
      detail.storeName,
      detail.storeNameAr,
      this.localeService.locale(),
    );
  }

  protected variantTitle(variant: ListingVariantDetailsDto): string {
    return pickLocalizedText(variant.title, this.localeService.locale());
  }

  protected selectVariant(variantId: string): void {
    this.selectedVariantId.set(variantId);
    this.addToCartSuccess.set(false);
    this.addToCartError.set(null);
  }

  protected addToCart(): void {
    const current = this.listing();
    const variant = this.selectedVariant();
    if (
      !current ||
      !variant ||
      !variant.isActive ||
      !variant.inStock ||
      this.addingToCart()
    ) {
      return;
    }

    this.addToCartSuccess.set(false);
    this.addToCartError.set(null);

    this.cartStore
      .addItem({
        skuId: variant.variantId,
        storeId: current.storeId,
        quantity: 1,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.addToCartSuccess.set(true);
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.addToCartError.set(
            problem?.detail ?? problem?.title ?? this.t('pdp.addToCartError'),
          );
        },
      });
  }

  protected retryLoad(): void {
    const listingId = this.activeListingId();
    if (listingId) {
      this.loadListing(listingId);
    }
  }

  private loadActivePromotions(): void {
    this.pricingService
      .listPromotions({ activeOnly: true })
      .pipe(
        catchError(() => of([] as readonly PromotionDto[])),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((promotions) => {
        this.activePromotions.set(promotions);
      });
  }

  private loadListing(listingId: string): void {
    this.loading.set(true);
    this.hasLoadError.set(false);
    this.problem.set(null);
    this.selectedVariantId.set(null);
    this.addToCartSuccess.set(false);
    this.addToCartError.set(null);

    this.catalogApi
      .getListingDetails(listingId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.listing.set(response.listing);
          this.loading.set(false);
        },
        error: (error: unknown) => {
          this.listing.set(null);
          this.problem.set(extractProblemDetails(error));
          this.hasLoadError.set(true);
          this.loading.set(false);
        },
      });
  }
}
