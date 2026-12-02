import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  signal,
} from '@angular/core';
import { extractProblemDetails } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { InventoryPricingApiClient } from './inventory-pricing.api';
import { SkuPriceDto, StockItemDto } from './inventory-pricing.models';
import {
  InventoryPricingTranslationKey,
  translateInventoryPricing,
} from './inventory-pricing.translations';

const EGP_DECIMAL_PATTERN = /^\d+(\.\d{1,2})?$/;

function formatMinorUnitsToEgp(minorUnits: number): string {
  return (minorUnits / 100).toFixed(2);
}

function parseEgpToMinorUnits(raw: string): number | null {
  const trimmed = raw.trim();
  if (!EGP_DECIMAL_PATTERN.test(trimmed)) {
    return null;
  }

  const parsed = Number(trimmed);
  if (!Number.isFinite(parsed) || parsed < 0) {
    return null;
  }

  return Math.round(parsed * 100);
}

@Component({
  selector: 'orbit-inventory-pricing',
  standalone: true,
  templateUrl: './inventory-pricing.component.html',
  styleUrl: './inventory-pricing.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class InventoryPricingComponent {
  private readonly api = inject(InventoryPricingApiClient);
  private readonly localeService = inject(LocaleService);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;

  // Stock adjustment signals
  readonly stockItemId = signal<string>('');
  readonly stockDelta = signal<string>('0');
  readonly stockReason = signal<string>('');
  readonly stockReference = signal<string>('');
  readonly adjustingStock = signal<boolean>(false);
  readonly stockStatus = signal<string | null>(null);
  readonly stockError = signal<string | null>(null);
  readonly stockFieldErrors = signal<
    Readonly<Record<string, readonly string[]>>
  >({});
  readonly lastStockItem = signal<StockItemDto | null>(null);

  // Price management signals
  readonly skuId = signal<string>('');
  readonly unitPriceEgp = signal<string>('0.00');
  readonly effectiveFrom = signal<string>('');
  readonly effectiveTo = signal<string>('');
  readonly loadingPrice = signal<boolean>(false);
  readonly savingPrice = signal<boolean>(false);
  readonly priceStatus = signal<string | null>(null);
  readonly priceError = signal<string | null>(null);
  readonly priceFieldErrors = signal<
    Readonly<Record<string, readonly string[]>>
  >({});
  readonly currentSkuPrice = signal<SkuPriceDto | null>(null);

  readonly formattedCurrentPrice = computed(() => {
    const price = this.currentSkuPrice();
    if (!price) {
      return null;
    }
    return `${formatMinorUnitsToEgp(price.unitPriceMinorUnits)} ${price.currencyCode}`;
  });

  readonly formattedTaxRatePercent = computed(() => {
    const price = this.currentSkuPrice();
    if (!price) {
      return null;
    }
    return `${Math.round(price.taxRate * 100)}%`;
  });

  t(key: InventoryPricingTranslationKey): string {
    return translateInventoryPricing(this.locale(), key);
  }

  submitStockAdjustment(): void {
    const id = this.stockItemId().trim();
    const reason = this.stockReason().trim();
    const delta = Number(this.stockDelta().trim());
    const reference = this.stockReference().trim();

    if (!id || !reason || !Number.isInteger(delta) || delta === 0) {
      this.stockError.set(this.t('inventoryPricing.stockInvalid'));
      return;
    }

    this.adjustingStock.set(true);
    this.stockStatus.set(null);
    this.stockError.set(null);
    this.stockFieldErrors.set({});

    this.api
      .adjustStock(id, {
        delta,
        reason,
        reference: reference.length > 0 ? reference : null,
      })
      .subscribe({
        next: (updated) => {
          this.lastStockItem.set(updated);
          this.stockStatus.set(this.t('inventoryPricing.stockUpdated'));
          this.adjustingStock.set(false);
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.stockError.set(
            problem?.detail ?? problem?.title ?? 'Request failed.',
          );
          this.stockFieldErrors.set(problem?.errors ?? {});
          this.adjustingStock.set(false);
        },
      });
  }

  lookupSkuPrice(): void {
    const id = this.skuId().trim();
    if (!id) {
      this.priceError.set(this.t('inventoryPricing.skuIdRequired'));
      return;
    }

    this.loadingPrice.set(true);
    this.priceStatus.set(null);
    this.priceError.set(null);
    this.priceFieldErrors.set({});

    this.api.getSkuPrice(id).subscribe({
      next: (dto) => {
        this.currentSkuPrice.set(dto);
        this.unitPriceEgp.set(formatMinorUnitsToEgp(dto.unitPriceMinorUnits));
        this.loadingPrice.set(false);
      },
      error: (err: unknown) => {
        const problem = extractProblemDetails(err);
        this.priceError.set(
          problem?.detail ?? problem?.title ?? 'Request failed.',
        );
        this.priceFieldErrors.set(problem?.errors ?? {});
        this.loadingPrice.set(false);
      },
    });
  }

  submitPriceUpdate(): void {
    const id = this.skuId().trim();
    const minorUnits = parseEgpToMinorUnits(this.unitPriceEgp());
    if (!id || minorUnits === null) {
      this.priceError.set(this.t('inventoryPricing.priceInvalid'));
      return;
    }

    const from = this.effectiveFrom().trim();
    const to = this.effectiveTo().trim();

    this.savingPrice.set(true);
    this.priceStatus.set(null);
    this.priceError.set(null);
    this.priceFieldErrors.set({});

    this.api
      .setSkuPrice(id, {
        unitPriceMinorUnits: minorUnits,
        currencyCode: 'EGP',
        effectiveFrom: from.length > 0 ? from : null,
        effectiveTo: to.length > 0 ? to : null,
      })
      .subscribe({
        next: (updated) => {
          this.currentSkuPrice.set(updated);
          this.unitPriceEgp.set(
            formatMinorUnitsToEgp(updated.unitPriceMinorUnits),
          );
          this.priceStatus.set(this.t('inventoryPricing.priceUpdated'));
          this.savingPrice.set(false);
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.priceError.set(
            problem?.detail ?? problem?.title ?? 'Request failed.',
          );
          this.priceFieldErrors.set(problem?.errors ?? {});
          this.savingPrice.set(false);
        },
      });
  }
}
