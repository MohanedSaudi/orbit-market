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
import { RouterLink } from '@angular/router';
import {
  CategoryTreeNodeDto,
  extractProblemDetails,
  PricingService,
  ProblemDetailsResponse,
  PromotionDto,
} from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { catchError, EMPTY, of, Subject, switchMap, take } from 'rxjs';
import { AdBannerSlotComponent } from '../ads/ad-banner-slot.component';
import { StorefrontAdsApiClient } from '../ads/ads.api';
import { AdsClickTrackerService } from '../ads/ads-click-tracker.service';
import { AdSlotCode, SponsoredSlotDto } from '../ads/ads.models';
import { SponsoredBadgeComponent } from '../ads/sponsored-badge.component';
import { CatalogStorefrontApiClient } from './catalog.api';
import { ListingPromoBadgeComponent } from './listing-promo-badge.component';
import {
  flattenCategoryTree,
  flattenProblemErrors,
  formatMinorPrice,
  ListingSortOption,
  ListingSummaryDto,
  parseMajorPriceToMinor,
  pickLocalizedText,
  pickStoreName,
  SearchListingsParams,
} from './catalog.models';
import {
  CatalogTranslationKey,
  translateCatalog,
} from './catalog.translations';

const DEFAULT_PAGE_SIZE = 20;
const RATING_STEPS: readonly string[] = ['4.5', '4', '3', '2', '1'];

@Component({
  selector: 'orbit-catalog-search',
  imports: [
    RouterLink,
    ListingPromoBadgeComponent,
    AdBannerSlotComponent,
    SponsoredBadgeComponent,
  ],
  templateUrl: './catalog-search.component.html',
  styleUrl: './catalog-search.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CatalogSearchComponent implements OnInit {
  private readonly catalogApi = inject(CatalogStorefrontApiClient);
  private readonly pricingService = inject(PricingService);
  private readonly adsApi = inject(StorefrontAdsApiClient);
  private readonly clickTracker = inject(AdsClickTrackerService);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly ratingOptions = RATING_STEPS;

  protected readonly query = signal('');
  protected readonly categoryId = signal('');
  protected readonly brand = signal('');
  protected readonly minPrice = signal('');
  protected readonly maxPrice = signal('');
  protected readonly minRating = signal('');
  protected readonly sortBy = signal<ListingSortOption>('');

  private readonly categoryTree = signal<readonly CategoryTreeNodeDto[]>([]);
  protected readonly categoryOptions = computed(() =>
    flattenCategoryTree(this.categoryTree(), this.localeService.locale()),
  );

  protected readonly items = signal<readonly ListingSummaryDto[]>([]);
  protected readonly activePromotions = signal<readonly PromotionDto[]>([]);
  protected readonly sponsoredSlots = signal<readonly SponsoredSlotDto[]>([]);
  protected readonly activeBannerSlot = computed<AdSlotCode>(() =>
    this.categoryId().trim() ? 'CATEGORY_TOP' : 'HOMEPAGE_HERO',
  );
  private readonly sponsoredSlotByProductId = computed(() => {
    const map = new Map<string, SponsoredSlotDto>();
    for (const slot of this.sponsoredSlots()) {
      if (!map.has(slot.productId)) {
        map.set(slot.productId, slot);
      }
    }
    return map;
  });
  protected readonly loading = signal(true);
  protected readonly problem = signal<ProblemDetailsResponse | null>(null);
  protected readonly hasLoadError = signal(false);
  protected readonly validationErrorKey = signal<CatalogTranslationKey | null>(
    null,
  );

  private readonly currentCursor = signal<string | null>(null);
  private readonly cursorHistory = signal<readonly (string | null)[]>([]);
  protected readonly nextCursor = signal<string | null>(null);
  protected readonly hasMore = signal(false);

  protected readonly pageNumber = computed(
    () => this.cursorHistory().length + 1,
  );
  protected readonly canGoPrevious = computed(
    () => this.cursorHistory().length > 0 && !this.loading(),
  );
  protected readonly canGoNext = computed(
    () => this.hasMore() && this.nextCursor() !== null && !this.loading(),
  );
  protected readonly problemFieldErrors = computed(() =>
    flattenProblemErrors(this.problem()),
  );

  private readonly searchRequests$ = new Subject<SearchListingsParams>();
  private readonly sponsoredRequests$ = new Subject<SearchListingsParams>();

  ngOnInit(): void {
    this.searchRequests$
      .pipe(
        switchMap((params) =>
          this.catalogApi.searchListings(params).pipe(
            catchError((error: unknown) => {
              this.problem.set(extractProblemDetails(error));
              this.hasLoadError.set(true);
              this.loading.set(false);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((response) => {
        this.items.set(response.items);
        this.nextCursor.set(response.nextCursor);
        this.hasMore.set(response.hasMore);
        this.loading.set(false);
      });

    this.sponsoredRequests$
      .pipe(
        switchMap((params) =>
          this.adsApi
            .getSponsoredSlots({ q: params.q, categoryId: params.categoryId })
            .pipe(
              take(1),
              catchError(() => of([] as readonly SponsoredSlotDto[])),
            ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((slots) => this.sponsoredSlots.set(slots));

    this.loadCategories();
    this.loadActivePromotions();
    this.fetchListings(null);
  }

  protected promotionForStore(storeId: string): PromotionDto | null {
    return (
      this.activePromotions().find((promo) => promo.storeId === storeId) ?? null
    );
  }

  protected sponsoredSlotForProduct(
    productId: string,
  ): SponsoredSlotDto | null {
    return this.sponsoredSlotByProductId().get(productId) ?? null;
  }

  protected onListingCardClick(productId: string): void {
    const slot = this.sponsoredSlotForProduct(productId);
    if (slot) {
      this.clickTracker.trackClick(slot.clickToken, slot.tokenExpiresAt);
    }
  }

  private loadActivePromotions(): void {
    this.pricingService
      .listPromotions({ activeOnly: true })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (promos) => this.activePromotions.set(promos),
        error: () => undefined,
      });
  }

  protected t(key: CatalogTranslationKey): string {
    return translateCatalog(this.localeService.locale(), key);
  }

  protected localizedTitle(item: ListingSummaryDto): string {
    return pickLocalizedText(item.title, this.localeService.locale());
  }

  protected localizedStore(item: ListingSummaryDto): string {
    return pickStoreName(
      item.storeName,
      item.storeNameAr,
      this.localeService.locale(),
    );
  }

  protected formattedPrice(item: ListingSummaryDto): string | null {
    return formatMinorPrice(
      item.minPriceMinor,
      item.currency,
      this.localeService.locale(),
    );
  }

  protected onQueryInput(event: Event): void {
    this.query.set((event.target as HTMLInputElement).value);
  }

  protected onCategoryChange(event: Event): void {
    this.categoryId.set((event.target as HTMLSelectElement).value);
  }

  protected onBrandInput(event: Event): void {
    this.brand.set((event.target as HTMLInputElement).value);
  }

  protected onMinPriceInput(event: Event): void {
    this.minPrice.set((event.target as HTMLInputElement).value);
  }

  protected onMaxPriceInput(event: Event): void {
    this.maxPrice.set((event.target as HTMLInputElement).value);
  }

  protected onMinRatingChange(event: Event): void {
    this.minRating.set((event.target as HTMLSelectElement).value);
  }

  protected onSortChange(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.sortBy.set(this.toSortOption(value));
  }

  protected onSearchSubmit(event: Event): void {
    event.preventDefault();
    this.cursorHistory.set([]);
    this.currentCursor.set(null);
    this.fetchListings(null);
  }

  protected resetFilters(): void {
    this.query.set('');
    this.categoryId.set('');
    this.brand.set('');
    this.minPrice.set('');
    this.maxPrice.set('');
    this.minRating.set('');
    this.sortBy.set('');
    this.validationErrorKey.set(null);
    this.cursorHistory.set([]);
    this.currentCursor.set(null);
    this.fetchListings(null);
  }

  protected retrySearch(): void {
    this.fetchListings(this.currentCursor());
  }

  protected goToNextPage(): void {
    const next = this.nextCursor();
    if (!this.canGoNext() || !next) {
      return;
    }

    this.cursorHistory.update((history) => [...history, this.currentCursor()]);
    this.currentCursor.set(next);
    this.fetchListings(next);
  }

  protected goToPreviousPage(): void {
    const history = this.cursorHistory();
    if (history.length === 0 || this.loading()) {
      return;
    }

    const previousCursor = history[history.length - 1] ?? null;
    this.cursorHistory.set(history.slice(0, -1));
    this.currentCursor.set(previousCursor);
    this.fetchListings(previousCursor);
  }

  private loadCategories(): void {
    this.catalogApi
      .getCategoryTree()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.categoryTree.set(response.categories);
        },
        error: () => {
          this.categoryTree.set([]);
        },
      });
  }

  private fetchListings(cursor: string | null): void {
    const params = this.buildSearchParams(cursor);
    if (!params) {
      return;
    }

    this.loading.set(true);
    this.hasLoadError.set(false);
    this.problem.set(null);
    this.validationErrorKey.set(null);

    this.sponsoredRequests$.next(params);
    this.searchRequests$.next(params);
  }

  private buildSearchParams(
    cursor: string | null,
  ): SearchListingsParams | null {
    const minMinor = parseMajorPriceToMinor(this.minPrice());
    const maxMinor = parseMajorPriceToMinor(this.maxPrice());

    if (
      (minMinor !== null && Number.isNaN(minMinor)) ||
      (maxMinor !== null && Number.isNaN(maxMinor)) ||
      (minMinor !== null && maxMinor !== null && minMinor > maxMinor)
    ) {
      this.validationErrorKey.set('results.invalidPriceRange');
      this.problem.set(null);
      this.hasLoadError.set(false);
      return null;
    }

    const parsedRating = this.minRating().trim()
      ? Number(this.minRating())
      : undefined;

    return {
      q: this.query().trim() || undefined,
      categoryId: this.categoryId().trim() || undefined,
      brand: this.brand().trim() || undefined,
      minPriceMinor: minMinor ?? undefined,
      maxPriceMinor: maxMinor ?? undefined,
      minRating:
        parsedRating !== undefined && Number.isFinite(parsedRating)
          ? parsedRating
          : undefined,
      sortBy: this.sortBy() || undefined,
      cursor,
      pageSize: DEFAULT_PAGE_SIZE,
    };
  }

  private toSortOption(raw: string): ListingSortOption {
    switch (raw) {
      case 'relevance':
      case 'newest':
      case 'price_asc':
      case 'price_desc':
      case 'rating_desc':
        return raw;
      default:
        return '';
    }
  }
}
