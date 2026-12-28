import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  OnInit,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, EMPTY, Subject, switchMap } from 'rxjs';
import {
  CatalogModerationApiClient,
  extractProblemDetails,
  VendorApplicationDto,
  VendorProductListItemDto,
  VendorsApiClient,
} from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import {
  ModerationTranslationKey,
  translateModeration,
} from './moderation.translations';

@Component({
  selector: 'orbit-admin-moderation-queue',
  standalone: true,
  templateUrl: './admin-moderation-queue.component.html',
  styleUrl: './admin-moderation-queue.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminModerationQueueComponent implements OnInit {
  private readonly vendorsApi = inject(VendorsApiClient);
  private readonly catalogApi = inject(CatalogModerationApiClient);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly storeProductsRequests$ = new Subject<string>();

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;

  // Vendor applications queue state
  readonly pendingApplications = signal<readonly VendorApplicationDto[]>([]);
  readonly vendorsLoading = signal(false);
  readonly vendorsLoadError = signal<string | null>(null);
  readonly vendorActionMessage = signal<string | null>(null);
  readonly vendorActionError = signal<string | null>(null);
  readonly vendorBusyId = signal<string | null>(null);
  readonly vendorRejectReasons = signal<Readonly<Record<string, string>>>({});
  readonly vendorRejectErrors = signal<Readonly<Record<string, string>>>({});

  // Product moderation queue state
  readonly storeIdInput = signal('');
  readonly activeStoreId = signal<string | null>(null);
  readonly recentStoreIds = signal<readonly string[]>([]);
  readonly submittedProducts = signal<readonly VendorProductListItemDto[]>([]);
  readonly productsLoading = signal(false);
  readonly productsLoadError = signal<string | null>(null);
  readonly productActionMessage = signal<string | null>(null);
  readonly productActionError = signal<string | null>(null);
  readonly productBusyId = signal<string | null>(null);
  readonly productRejectReasons = signal<Readonly<Record<string, string>>>({});
  readonly productRejectErrors = signal<Readonly<Record<string, string>>>({});

  ngOnInit(): void {
    this.storeProductsRequests$
      .pipe(
        switchMap((storeId) =>
          this.catalogApi.listSubmittedProductsByStore(storeId).pipe(
            catchError((err: unknown) => {
              const problem = extractProblemDetails(err);
              this.productsLoadError.set(
                problem?.detail ?? this.t('moderation.productsLoadError'),
              );
              this.productsLoading.set(false);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((response) => {
        this.submittedProducts.set(response.items);
        this.productsLoading.set(false);
      });
    this.loadPendingApplications();
  }

  t(key: ModerationTranslationKey): string {
    return translateModeration(this.locale(), key);
  }

  productTitle(product: VendorProductListItemDto): string {
    return this.locale() === 'ar-EG' ? product.title.ar : product.title.en;
  }

  vendorReason(applicationId: string): string {
    return this.vendorRejectReasons()[applicationId] ?? '';
  }

  vendorReasonError(applicationId: string): string | null {
    return this.vendorRejectErrors()[applicationId] ?? null;
  }

  productReason(productId: string): string {
    return this.productRejectReasons()[productId] ?? '';
  }

  productReasonError(productId: string): string | null {
    return this.productRejectErrors()[productId] ?? null;
  }

  loadPendingApplications(): void {
    this.vendorsLoading.set(true);
    this.vendorsLoadError.set(null);

    this.vendorsApi
      .listPendingApplications()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => {
          this.pendingApplications.set(items);
          this.vendorsLoading.set(false);
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.vendorsLoadError.set(
            problem?.detail ?? this.t('moderation.vendorsLoadError'),
          );
          this.vendorsLoading.set(false);
        },
      });
  }

  onVendorRejectReasonInput(applicationId: string, event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.vendorRejectReasons.update((curr) => ({
      ...curr,
      [applicationId]: value,
    }));
    if (value.trim().length > 0) {
      this.clearVendorRejectError(applicationId);
    }
  }

  approveVendor(applicationId: string): void {
    if (this.vendorBusyId()) {
      return;
    }

    this.vendorBusyId.set(applicationId);
    this.vendorActionMessage.set(null);
    this.vendorActionError.set(null);

    this.vendorsApi
      .approveApplication(applicationId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => {
          this.vendorBusyId.set(null);
          this.vendorActionMessage.set(
            `${this.t('moderation.vendorApprovedSuccess')} ${response.storeId}`,
          );
          this.recentStoreIds.update((ids) =>
            ids.includes(response.storeId) ? ids : [response.storeId, ...ids],
          );
          this.loadPendingApplications();
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.vendorActionError.set(
            problem?.detail ?? this.t('moderation.vendorActionError'),
          );
          this.vendorBusyId.set(null);
        },
      });
  }

  rejectVendor(applicationId: string): void {
    if (this.vendorBusyId()) {
      return;
    }

    const reason = this.vendorReason(applicationId).trim();
    if (reason.length === 0) {
      this.vendorRejectErrors.update((curr) => ({
        ...curr,
        [applicationId]: this.t('moderation.rejectReasonRequired'),
      }));
      return;
    }

    this.clearVendorRejectError(applicationId);
    this.vendorBusyId.set(applicationId);
    this.vendorActionMessage.set(null);
    this.vendorActionError.set(null);

    this.vendorsApi
      .rejectApplication(applicationId, reason)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.vendorBusyId.set(null);
          this.vendorActionMessage.set(
            this.t('moderation.vendorRejectedSuccess'),
          );
          this.loadPendingApplications();
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.vendorActionError.set(
            problem?.detail ?? this.t('moderation.vendorActionError'),
          );
          this.vendorBusyId.set(null);
        },
      });
  }

  onStoreIdInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.storeIdInput.set(value);
  }

  selectRecentStore(storeId: string): void {
    this.storeIdInput.set(storeId);
    this.loadSubmittedProducts(storeId);
  }

  onLoadProductsSubmit(event: Event): void {
    event.preventDefault();
    const storeId = this.storeIdInput().trim();
    if (!storeId) {
      return;
    }
    this.loadSubmittedProducts(storeId);
  }

  loadSubmittedProducts(storeId: string): void {
    this.activeStoreId.set(storeId);
    this.productsLoading.set(true);
    this.productsLoadError.set(null);
    this.storeProductsRequests$.next(storeId);
  }

  onProductRejectReasonInput(productId: string, event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.productRejectReasons.update((curr) => ({
      ...curr,
      [productId]: value,
    }));
    if (value.trim().length > 0) {
      this.clearProductRejectError(productId);
    }
  }

  approveProduct(productId: string): void {
    if (this.productBusyId()) {
      return;
    }

    this.productBusyId.set(productId);
    this.productActionMessage.set(null);
    this.productActionError.set(null);

    this.catalogApi
      .approveProduct(productId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.productBusyId.set(null);
          this.productActionMessage.set(
            this.t('moderation.productApprovedSuccess'),
          );
          const storeId = this.activeStoreId();
          if (storeId) {
            this.loadSubmittedProducts(storeId);
          }
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.productActionError.set(
            problem?.detail ?? this.t('moderation.productActionError'),
          );
          this.productBusyId.set(null);
        },
      });
  }

  rejectProduct(productId: string): void {
    if (this.productBusyId()) {
      return;
    }

    const reason = this.productReason(productId).trim();
    if (reason.length === 0) {
      this.productRejectErrors.update((curr) => ({
        ...curr,
        [productId]: this.t('moderation.rejectReasonRequired'),
      }));
      return;
    }

    this.clearProductRejectError(productId);
    this.productBusyId.set(productId);
    this.productActionMessage.set(null);
    this.productActionError.set(null);

    this.catalogApi
      .rejectProduct(productId, reason)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.productBusyId.set(null);
          this.productActionMessage.set(
            this.t('moderation.productRejectedSuccess'),
          );
          const storeId = this.activeStoreId();
          if (storeId) {
            this.loadSubmittedProducts(storeId);
          }
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.productActionError.set(
            problem?.detail ?? this.t('moderation.productActionError'),
          );
          this.productBusyId.set(null);
        },
      });
  }

  private clearVendorRejectError(applicationId: string): void {
    this.vendorRejectErrors.update((curr) => {
      if (!(applicationId in curr)) {
        return curr;
      }
      const next = { ...curr };
      delete next[applicationId];
      return next;
    });
  }

  private clearProductRejectError(productId: string): void {
    this.productRejectErrors.update((curr) => {
      if (!(productId in curr)) {
        return curr;
      }
      const next = { ...curr };
      delete next[productId];
      return next;
    });
  }
}
