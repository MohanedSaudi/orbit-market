import { isPlatformBrowser } from '@angular/common';
import {
  computed,
  DOCUMENT,
  inject,
  Injectable,
  PLATFORM_ID,
  signal,
} from '@angular/core';
import { AuthService, AuthStore } from '@orbit-web/shared/auth';
import {
  extractProblemDetails,
  ProblemDetailsResponse,
} from '@orbit-web/shared/data-access';
import {
  catchError,
  finalize,
  Observable,
  switchMap,
  tap,
  throwError,
} from 'rxjs';
import { CartApiClient } from './cart.api';
import {
  AddCartItemRequest,
  CartResponse,
  groupCartItemsByVendor,
} from './cart.models';

export const GUEST_CART_PENDING_MERGE_KEY = 'orbit_guest_cart_pending_merge';

@Injectable({ providedIn: 'root' })
export class CartStore {
  private readonly cartApi = inject(CartApiClient);
  private readonly authService = inject(AuthService);
  private readonly authStore = inject(AuthStore);
  private readonly document = inject(DOCUMENT);
  private readonly platformId = inject(PLATFORM_ID);

  private readonly _cart = signal<CartResponse | null>(null);
  private readonly _loading = signal(false);
  private readonly _merging = signal(false);
  private readonly _mergedNotice = signal(false);
  private readonly _mutatingSkuId = signal<string | null>(null);
  private readonly _problem = signal<ProblemDetailsResponse | null>(null);

  readonly cart = this._cart.asReadonly();
  readonly loading = this._loading.asReadonly();
  readonly merging = this._merging.asReadonly();
  readonly mergedNotice = this._mergedNotice.asReadonly();
  readonly mutatingSkuId = this._mutatingSkuId.asReadonly();
  readonly problem = this._problem.asReadonly();

  readonly items = computed(() => this._cart()?.items ?? []);
  readonly currencyCode = computed(() => this._cart()?.currencyCode ?? 'EGP');
  readonly subtotalMinorUnits = computed(
    () => this._cart()?.subtotalMinorUnits ?? 0,
  );
  readonly vendorGroups = computed(() =>
    groupCartItemsByVendor(this.items(), this.currencyCode()),
  );
  readonly vendorCount = computed(() => this.vendorGroups().length);
  readonly totalQuantity = computed(() =>
    this.items().reduce((sum, item) => sum + item.quantity, 0),
  );
  readonly isEmpty = computed(() => this.items().length === 0);
  readonly hasUnavailablePrices = computed(() =>
    this.items().some((item) => !item.isPriceAvailable),
  );

  syncWithAuth(): Observable<CartResponse> {
    this._loading.set(true);
    this._problem.set(null);

    return this.authService.loadUser().pipe(
      switchMap(() => {
        const shouldMerge =
          this.authStore.isAuthenticated() &&
          (this.hasPendingMergeHint() ||
            (this._cart()?.isGuest === true && this.items().length > 0));

        if (shouldMerge) {
          this._merging.set(true);
          return this.cartApi.mergeGuestCart().pipe(
            tap((merged) => {
              this.clearPendingMergeHint();
              this._mergedNotice.set(true);
              this.applyCartResponse(merged);
            }),
            finalize(() => this._merging.set(false)),
          );
        }

        return this.cartApi
          .getCart()
          .pipe(tap((loaded) => this.applyCartResponse(loaded)));
      }),
      catchError((error: unknown) => {
        this._problem.set(extractProblemDetails(error));
        return throwError(() => error);
      }),
      finalize(() => this._loading.set(false)),
    );
  }

  loadCart(): Observable<CartResponse> {
    this._loading.set(true);
    this._problem.set(null);

    return this.cartApi.getCart().pipe(
      tap((loaded) => this.applyCartResponse(loaded)),
      catchError((error: unknown) => {
        this._problem.set(extractProblemDetails(error));
        return throwError(() => error);
      }),
      finalize(() => this._loading.set(false)),
    );
  }

  addItem(request: AddCartItemRequest): Observable<CartResponse> {
    this._mutatingSkuId.set(request.skuId);
    this._problem.set(null);

    return this.cartApi.addItem(request).pipe(
      tap((updated) => this.applyCartResponse(updated)),
      catchError((error: unknown) => {
        this._problem.set(extractProblemDetails(error));
        return throwError(() => error);
      }),
      finalize(() => this._mutatingSkuId.set(null)),
    );
  }

  changeItemQuantity(
    skuId: string,
    quantity: number,
  ): Observable<CartResponse> {
    this._mutatingSkuId.set(skuId);
    this._problem.set(null);

    return this.cartApi.changeItemQuantity(skuId, quantity).pipe(
      tap((updated) => this.applyCartResponse(updated)),
      catchError((error: unknown) => {
        this._problem.set(extractProblemDetails(error));
        return throwError(() => error);
      }),
      finalize(() => this._mutatingSkuId.set(null)),
    );
  }

  removeItem(skuId: string): Observable<CartResponse> {
    this._mutatingSkuId.set(skuId);
    this._problem.set(null);

    return this.cartApi.removeItem(skuId).pipe(
      tap((updated) => this.applyCartResponse(updated)),
      catchError((error: unknown) => {
        this._problem.set(extractProblemDetails(error));
        return throwError(() => error);
      }),
      finalize(() => this._mutatingSkuId.set(null)),
    );
  }

  markPendingMerge(): void {
    this.writePendingMergeHint(true);
  }

  clearMergedNotice(): void {
    this._mergedNotice.set(false);
  }

  private applyCartResponse(response: CartResponse): void {
    this._cart.set(response);
    if (response.isGuest && response.items.length > 0) {
      this.writePendingMergeHint(true);
    } else if (!response.isGuest) {
      this.clearPendingMergeHint();
    }
  }

  private hasPendingMergeHint(): boolean {
    if (!isPlatformBrowser(this.platformId)) {
      return false;
    }

    try {
      return (
        this.document.defaultView?.sessionStorage.getItem(
          GUEST_CART_PENDING_MERGE_KEY,
        ) === '1'
      );
    } catch {
      return false;
    }
  }

  private writePendingMergeHint(pending: boolean): void {
    if (!isPlatformBrowser(this.platformId)) {
      return;
    }

    try {
      const storage = this.document.defaultView?.sessionStorage;
      if (pending) {
        storage?.setItem(GUEST_CART_PENDING_MERGE_KEY, '1');
      } else {
        storage?.removeItem(GUEST_CART_PENDING_MERGE_KEY);
      }
    } catch {
      // Ignore storage quota or privacy-mode errors; cookie stays authoritative.
    }
  }

  private clearPendingMergeHint(): void {
    this.writePendingMergeHint(false);
  }
}
