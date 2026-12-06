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
import { ActivatedRoute } from '@angular/router';
import { extractProblemDetails } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { finalize } from 'rxjs';
import { VendorOrdersApiClient } from './vendor-orders.api';
import {
  CreateShipmentResponse,
  groupPickListBySubOrder,
  isSafeLabelUrl,
  UUID_PATTERN,
  VendorPickListLine,
  VendorShipmentItem,
} from './vendor-orders.models';
import {
  translateVendorOrders,
  VendorOrdersTranslationKey,
} from './vendor-orders.translations';

@Component({
  selector: 'orbit-vendor-orders',
  standalone: true,
  templateUrl: './vendor-orders.component.html',
  styleUrl: './vendor-orders.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class VendorOrdersComponent implements OnInit {
  private readonly api = inject(VendorOrdersApiClient);
  private readonly route = inject(ActivatedRoute);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;

  readonly storeIdInput = signal<string>('');
  readonly activeStoreId = signal<string | null>(null);
  readonly loadingPickList = signal<boolean>(false);
  readonly pickLines = signal<readonly VendorPickListLine[]>([]);
  readonly shipments = signal<readonly VendorShipmentItem[]>([]);
  readonly packedSubOrderIds = signal<readonly string[]>([]);
  readonly selectedPackedSubOrderId = signal<string>('');
  readonly packingSubOrderId = signal<string | null>(null);

  readonly carrierCode = signal<string>('');
  readonly manualTrackingNumber = signal<string>('');
  readonly creatingShipment = signal<boolean>(false);
  readonly createdShipment = signal<CreateShipmentResponse | null>(null);
  readonly errorMessage = signal<string | null>(null);

  readonly pickGroups = computed(() =>
    groupPickListBySubOrder(this.pickLines()),
  );

  readonly safeCreatedLabelUrl = computed(() => {
    const url = this.createdShipment()?.labelUrl;
    return isSafeLabelUrl(url) ? url : null;
  });

  ngOnInit(): void {
    const paramStoreId = this.route.snapshot.paramMap.get('storeId')?.trim();
    const queryStoreId = this.route.snapshot.queryParamMap
      .get('storeId')
      ?.trim();
    const resolved = paramStoreId || queryStoreId || '';
    if (resolved) {
      this.storeIdInput.set(resolved);
      if (UUID_PATTERN.test(resolved)) {
        this.loadStoreOrders(resolved);
      }
    }
  }

  t(key: VendorOrdersTranslationKey): string {
    return translateVendorOrders(this.locale(), key);
  }

  onStoreIdInput(event: Event): void {
    this.storeIdInput.set((event.target as HTMLInputElement).value);
    this.errorMessage.set(null);
  }

  onPackedSelectChange(event: Event): void {
    this.selectedPackedSubOrderId.set(
      (event.target as HTMLSelectElement).value,
    );
  }

  onCarrierInput(event: Event): void {
    this.carrierCode.set((event.target as HTMLInputElement).value);
  }

  onManualTrackingInput(event: Event): void {
    this.manualTrackingNumber.set((event.target as HTMLInputElement).value);
  }

  submitStoreLoad(): void {
    const trimmed = this.storeIdInput().trim();
    if (!UUID_PATTERN.test(trimmed)) {
      this.errorMessage.set(this.t('vendorOrders.storeIdInvalid'));
      return;
    }
    this.loadStoreOrders(trimmed);
  }

  packSubOrder(subOrderId: string): void {
    if (this.packingSubOrderId()) {
      return;
    }

    this.packingSubOrderId.set(subOrderId);
    this.errorMessage.set(null);

    this.api
      .packSubOrder(subOrderId)
      .pipe(
        finalize(() => this.packingSubOrderId.set(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => {
          this.pickLines.update((lines) =>
            lines.filter((line) => line.subOrderId !== res.subOrderId),
          );
          this.packedSubOrderIds.update((ids) =>
            ids.includes(res.subOrderId) ? ids : [...ids, res.subOrderId],
          );
          this.selectedPackedSubOrderId.set(res.subOrderId);
        },
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  submitCreateShipment(): void {
    const subOrderId = this.selectedPackedSubOrderId().trim();
    if (!subOrderId || this.creatingShipment()) {
      return;
    }

    const carrier = this.carrierCode().trim();
    const manualTracking = this.manualTrackingNumber().trim();

    this.creatingShipment.set(true);
    this.errorMessage.set(null);

    this.api
      .createShipment({
        subOrderId,
        carrierCode: carrier.length > 0 ? carrier : null,
        manualTrackingNumber: manualTracking.length > 0 ? manualTracking : null,
      })
      .pipe(
        finalize(() => this.creatingShipment.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (shipment) => {
          this.createdShipment.set(shipment);
          this.packedSubOrderIds.update((ids) =>
            ids.filter((id) => id !== shipment.subOrderId),
          );
          this.selectedPackedSubOrderId.set(this.packedSubOrderIds()[0] ?? '');
          this.carrierCode.set('');
          this.manualTrackingNumber.set('');
          const storeId = this.activeStoreId();
          if (storeId) {
            this.refreshShipments(storeId);
          }
        },
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  private loadStoreOrders(storeId: string): void {
    this.activeStoreId.set(storeId);
    this.loadingPickList.set(true);
    this.errorMessage.set(null);

    this.api
      .listPickList(storeId)
      .pipe(
        finalize(() => this.loadingPickList.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (response) => this.pickLines.set(response.lines),
        error: (err: unknown) => this.setProblemError(err),
      });

    this.refreshShipments(storeId);
  }

  private refreshShipments(storeId: string): void {
    this.api
      .listShipments(storeId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (response) => this.shipments.set(response.shipments),
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  private setProblemError(err: unknown): void {
    const problem = extractProblemDetails(err);
    this.errorMessage.set(
      problem?.detail ?? problem?.title ?? this.t('vendorOrders.errorFallback'),
    );
  }
}
