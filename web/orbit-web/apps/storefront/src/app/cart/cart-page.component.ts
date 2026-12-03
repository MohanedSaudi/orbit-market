import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  OnInit,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { AuthService, AuthStore } from '@orbit-web/shared/auth';
import { LocaleService } from '@orbit-web/shared/i18n';
import { CartItemResponse, formatOrderMoney } from './cart.models';
import { CartStore } from './cart.store';
import { CartTranslationKey, translateCart } from './cart.translations';

@Component({
  selector: 'orbit-cart-page',
  imports: [RouterLink],
  templateUrl: './cart-page.component.html',
  styleUrl: './cart-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CartPageComponent implements OnInit {
  private readonly authService = inject(AuthService);
  protected readonly authStore = inject(AuthStore);
  protected readonly cartStore = inject(CartStore);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly formattedSubtotal = computed(
    () =>
      formatOrderMoney(
        this.cartStore.subtotalMinorUnits(),
        this.cartStore.currencyCode(),
        this.localeService.locale(),
      ) ?? '',
  );

  protected readonly problemErrors = computed<readonly string[]>(() => {
    const errors = this.cartStore.problem()?.errors;
    return errors ? Object.values(errors).flat() : [];
  });

  ngOnInit(): void {
    this.syncCart();
  }

  protected t(key: CartTranslationKey): string {
    return translateCart(this.localeService.locale(), key);
  }

  protected formatMoney(
    minorUnits: number | null,
    currencyCode: string | null | undefined,
  ): string {
    return (
      formatOrderMoney(
        minorUnits,
        currencyCode ?? this.cartStore.currencyCode(),
        this.localeService.locale(),
      ) ?? this.t('cart.priceUnavailable')
    );
  }

  protected decrement(item: CartItemResponse): void {
    if (item.quantity <= 1) {
      this.remove(item.skuId);
      return;
    }

    this.cartStore
      .changeItemQuantity(item.skuId, item.quantity - 1)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ error: () => undefined });
  }

  protected increment(item: CartItemResponse): void {
    this.cartStore
      .changeItemQuantity(item.skuId, item.quantity + 1)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ error: () => undefined });
  }

  protected remove(skuId: string): void {
    this.cartStore
      .removeItem(skuId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ error: () => undefined });
  }

  protected signInToCheckout(): void {
    this.cartStore.markPendingMerge();
    this.authService.login({ returnUrl: '/checkout' });
  }

  protected retry(): void {
    this.syncCart();
  }

  private syncCart(): void {
    this.cartStore
      .syncWithAuth()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ error: () => undefined });
  }
}
