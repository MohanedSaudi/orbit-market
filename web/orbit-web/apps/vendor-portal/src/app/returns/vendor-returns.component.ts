import {
  ChangeDetectionStrategy,
  Component,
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
import {
  UUID_PATTERN,
  VendorPickListLine,
  VendorShipmentItem,
} from '../orders/vendor-orders.models';
import { VendorReturnsApiClient } from './vendor-returns.api';
import {
  CancelOrderLineResponse,
  DamagedStockItemDto,
  EMPTY_INSPECT_DRAFT,
  formatReturnMoney,
  InspectDraft,
  InspectionCondition,
  InspectionResultDto,
  isSafePhotoUrl,
  VendorReturnRequestItem,
} from './vendor-returns.models';
import {
  translateVendorReturns,
  VendorReturnsTranslationKey,
} from './vendor-returns.translations';

const RETURN_STATUS_FILTERS: readonly string[] = [
  '',
  'Requested',
  'Approved',
  'Rejected',
  'Completed',
];

@Component({
  selector: 'orbit-vendor-returns',
  standalone: true,
  templateUrl: './vendor-returns.component.html',
  styleUrl: './vendor-returns.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class VendorReturnsComponent implements OnInit {
  private readonly api = inject(VendorReturnsApiClient);
  private readonly route = inject(ActivatedRoute);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;
  readonly statusFilters = RETURN_STATUS_FILTERS;

  readonly storeIdInput = signal<string>('');
  readonly activeStoreId = signal<string | null>(null);
  readonly statusFilter = signal<string>('');
  readonly loading = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);

  readonly returns = signal<readonly VendorReturnRequestItem[]>([]);
  readonly pickLines = signal<readonly VendorPickListLine[]>([]);
  readonly shipments = signal<readonly VendorShipmentItem[]>([]);
  readonly damagedItems = signal<readonly DamagedStockItemDto[]>([]);

  readonly rejectReasons = signal<Readonly<Record<string, string>>>({});
  readonly lineCancelReasons = signal<Readonly<Record<string, string>>>({});
  readonly inspectDrafts = signal<Readonly<Record<string, InspectDraft>>>({});
  readonly inspectionResults = signal<
    Readonly<Record<string, InspectionResultDto>>
  >({});
  readonly receivedReturns = signal<Readonly<Record<string, boolean>>>({});
  readonly busyReturnId = signal<string | null>(null);
  readonly busyLineId = signal<string | null>(null);
  readonly lastLineCancel = signal<CancelOrderLineResponse | null>(null);

  ngOnInit(): void {
    const paramStoreId = this.route.snapshot.paramMap.get('storeId')?.trim();
    const queryStoreId = this.route.snapshot.queryParamMap
      .get('storeId')
      ?.trim();
    const resolved = paramStoreId || queryStoreId || '';
    if (resolved) {
      this.storeIdInput.set(resolved);
      if (UUID_PATTERN.test(resolved)) {
        this.loadStoreData(resolved);
      }
    }
  }

  t(key: VendorReturnsTranslationKey): string {
    return translateVendorReturns(this.locale(), key);
  }

  formatMoney(minorUnits: number, currencyCode: string): string {
    return formatReturnMoney(minorUnits, currencyCode, this.locale());
  }

  safePhotos(urls: readonly string[]): readonly string[] {
    return urls.filter((url) => isSafePhotoUrl(url));
  }

  returnShipmentFor(subOrderId: string): VendorShipmentItem | null {
    return (
      this.shipments().find(
        (s) => s.subOrderId === subOrderId && s.direction === 'Return',
      ) ?? null
    );
  }

  onStoreIdInput(event: Event): void {
    this.storeIdInput.set((event.target as HTMLInputElement).value);
    this.errorMessage.set(null);
  }

  submitStoreLoad(): void {
    const trimmed = this.storeIdInput().trim();
    if (!UUID_PATTERN.test(trimmed)) {
      this.errorMessage.set(this.t('vendorReturns.storeIdInvalid'));
      return;
    }
    this.loadStoreData(trimmed);
  }

  onStatusFilterChange(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.statusFilter.set(value);
    const storeId = this.activeStoreId();
    if (storeId) {
      this.loadReturns(storeId);
    }
  }

  onRejectReasonInput(returnId: string, event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.rejectReasons.update((map) => ({ ...map, [returnId]: value }));
  }

  onLineCancelReasonInput(orderLineId: string, event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.lineCancelReasons.update((map) => ({ ...map, [orderLineId]: value }));
  }

  inspectDraftFor(returnId: string): InspectDraft {
    return this.inspectDrafts()[returnId] ?? EMPTY_INSPECT_DRAFT;
  }

  setInspectDraft(returnId: string, patch: Partial<InspectDraft>): void {
    const current = this.inspectDraftFor(returnId);
    this.inspectDrafts.update((map) => ({
      ...map,
      [returnId]: { ...current, ...patch },
    }));
  }

  onInspectField(
    returnId: string,
    field: keyof InspectDraft,
    event: Event,
  ): void {
    const value = (event.target as HTMLInputElement | HTMLSelectElement).value;
    if (field === 'condition') {
      this.setInspectDraft(returnId, {
        condition: value as InspectionCondition,
      });
      return;
    }
    this.setInspectDraft(returnId, { [field]: value });
  }

  approveReturn(returnId: string): void {
    if (this.busyReturnId()) {
      return;
    }
    this.busyReturnId.set(returnId);
    this.errorMessage.set(null);

    this.api
      .approveReturn(returnId)
      .pipe(
        finalize(() => this.busyReturnId.set(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (updated) => this.replaceReturn(updated),
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  rejectReturn(returnId: string): void {
    if (this.busyReturnId()) {
      return;
    }
    const reason = (this.rejectReasons()[returnId] ?? '').trim();
    if (reason.length === 0 || reason.length > 500) {
      this.errorMessage.set(this.t('vendorReturns.rejectReasonRequired'));
      return;
    }

    this.busyReturnId.set(returnId);
    this.errorMessage.set(null);

    this.api
      .rejectReturn(returnId, { rejectionReason: reason })
      .pipe(
        finalize(() => this.busyReturnId.set(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (updated) => this.replaceReturn(updated),
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  receiveReturnShipment(returnId: string, shipmentId: string): void {
    if (this.busyReturnId()) {
      return;
    }
    this.busyReturnId.set(returnId);
    this.errorMessage.set(null);

    this.api
      .receiveReturn(shipmentId)
      .pipe(
        finalize(() => this.busyReturnId.set(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () =>
          this.receivedReturns.update((map) => ({ ...map, [returnId]: true })),
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  submitInspection(item: VendorReturnRequestItem): void {
    if (this.busyReturnId()) {
      return;
    }
    const draft = this.inspectDraftFor(item.returnRequestId);
    const stockItemId = draft.stockItemId.trim();
    const quantity = Number.parseInt(draft.quantity, 10);
    if (
      !UUID_PATTERN.test(stockItemId) ||
      !Number.isInteger(quantity) ||
      quantity <= 0
    ) {
      this.errorMessage.set(this.t('vendorReturns.stockItemIdInvalid'));
      return;
    }

    const trimmedNotes = draft.notes.trim();
    this.busyReturnId.set(item.returnRequestId);
    this.errorMessage.set(null);

    this.api
      .inspectReturnedItem(item.subOrderId, {
        stockItemId,
        quantity,
        condition: draft.condition,
        notes: trimmedNotes.length > 0 ? trimmedNotes : null,
      })
      .pipe(
        finalize(() => this.busyReturnId.set(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (result) => {
          this.inspectionResults.update((map) => ({
            ...map,
            [item.returnRequestId]: result,
          }));
          const storeId = this.activeStoreId();
          if (draft.condition === 'Damaged' && storeId) {
            this.loadDamagedStock(storeId);
          }
        },
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  completeReturn(returnId: string): void {
    if (this.busyReturnId()) {
      return;
    }
    this.busyReturnId.set(returnId);
    this.errorMessage.set(null);

    this.api
      .completeReturn(returnId, {})
      .pipe(
        finalize(() => this.busyReturnId.set(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (updated) => this.replaceReturn(updated),
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  cancelPickLine(line: VendorPickListLine): void {
    if (this.busyLineId()) {
      return;
    }
    const reason = (this.lineCancelReasons()[line.orderLineId] ?? '').trim();
    if (reason.length === 0 || reason.length > 500) {
      this.errorMessage.set(this.t('vendorReturns.cancelLineReasonRequired'));
      return;
    }

    this.busyLineId.set(line.orderLineId);
    this.errorMessage.set(null);

    this.api
      .cancelOrderLine(line.subOrderId, line.orderLineId, { reason })
      .pipe(
        finalize(() => this.busyLineId.set(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => {
          this.lastLineCancel.set(res);
          this.pickLines.update((items) =>
            items.filter((item) => item.orderLineId !== res.orderLineId),
          );
        },
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  private loadStoreData(storeId: string): void {
    this.activeStoreId.set(storeId);
    this.errorMessage.set(null);
    this.lastLineCancel.set(null);
    this.loadReturns(storeId);
    this.loadPickList(storeId);
    this.loadShipments(storeId);
    this.loadDamagedStock(storeId);
  }

  private loadReturns(storeId: string): void {
    this.loading.set(true);
    this.api
      .listReturns(storeId, this.statusFilter() || null)
      .pipe(
        finalize(() => this.loading.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => this.returns.set(res.returns),
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  private loadPickList(storeId: string): void {
    this.api
      .listPickList(storeId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => this.pickLines.set(res.lines),
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  private loadShipments(storeId: string): void {
    this.api
      .listShipments(storeId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => this.shipments.set(res.shipments),
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  private loadDamagedStock(storeId: string): void {
    this.api
      .listDamagedStock(storeId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => this.damagedItems.set(res.items),
        error: (err: unknown) => this.setProblemError(err),
      });
  }

  private replaceReturn(updated: VendorReturnRequestItem): void {
    this.returns.update((items) =>
      items.map((item) =>
        item.returnRequestId === updated.returnRequestId ? updated : item,
      ),
    );
  }

  private setProblemError(err: unknown): void {
    const problem = extractProblemDetails(err);
    this.errorMessage.set(
      problem?.detail ??
        problem?.title ??
        this.t('vendorReturns.errorFallback'),
    );
  }
}
