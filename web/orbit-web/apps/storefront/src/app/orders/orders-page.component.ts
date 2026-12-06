import { HttpErrorResponse } from '@angular/common/http';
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
import { formatOrderMoney } from '../cart/cart.models';
import { OrdersApiClient } from './orders.api';
import {
  BuyerOrderSummary,
  canCancelSubOrder,
  extractShipmentId,
  GetOrderTimelineResponse,
  shouldShowReturnGuidance,
  TrackShipmentResponse,
} from './orders.models';
import {
  OrdersTranslationKey,
  translateOrders,
  translateOrderStatus,
} from './orders.translations';

const CANNOT_CANCEL_AFTER_SHIPMENT = 'SubOrder.CannotCancelAfterShipment';
const STATUS_FILTERS: readonly string[] = [
  '',
  'Confirmed',
  'Packed',
  'Shipped',
  'Delivered',
  'Completed',
  'Cancelled',
];

@Component({
  selector: 'orbit-orders-page',
  standalone: true,
  templateUrl: './orders-page.component.html',
  styleUrl: './orders-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OrdersPageComponent implements OnInit {
  private readonly api = inject(OrdersApiClient);
  private readonly route = inject(ActivatedRoute);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;
  readonly statusFilters = STATUS_FILTERS;

  readonly orders = signal<readonly BuyerOrderSummary[]>([]);
  readonly statusFilter = signal<string>('');
  readonly loadingList = signal<boolean>(false);
  readonly listError = signal<string | null>(null);

  readonly selectedSubOrderId = signal<string | null>(null);
  readonly timeline = signal<GetOrderTimelineResponse | null>(null);
  readonly loadingTimeline = signal<boolean>(false);
  readonly timelineError = signal<string | null>(null);

  readonly shipment = signal<TrackShipmentResponse | null>(null);
  readonly loadingShipment = signal<boolean>(false);

  readonly cancelReason = signal<string>('');
  readonly cancelling = signal<boolean>(false);
  readonly cancelError = signal<string | null>(null);
  readonly cancelSuccess = signal<string | null>(null);
  readonly postShipConflict = signal<boolean>(false);

  readonly selectedOrder = computed(
    () =>
      this.orders().find((o) => o.subOrderId === this.selectedSubOrderId()) ??
      null,
  );

  readonly activeStatus = computed(
    () =>
      this.timeline()?.currentStatus ?? this.selectedOrder()?.status ?? null,
  );

  readonly canCancel = computed(() => canCancelSubOrder(this.activeStatus()));

  readonly showReturnGuidance = computed(
    () =>
      this.postShipConflict() || shouldShowReturnGuidance(this.activeStatus()),
  );

  ngOnInit(): void {
    const routeId = this.route.snapshot.paramMap.get('subOrderId')?.trim();
    if (routeId) {
      this.selectedSubOrderId.set(routeId);
    }
    this.loadOrders();
  }

  t(key: OrdersTranslationKey): string {
    return translateOrders(this.locale(), key);
  }

  statusLabel(status: string): string {
    return translateOrderStatus(this.locale(), status);
  }

  formatMoney(minorUnits: number, currencyCode: string): string {
    return formatOrderMoney(minorUnits, currencyCode, this.locale()) ?? '';
  }

  onFilterChange(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.statusFilter.set(value);
    this.loadOrders();
  }

  onCancelReasonInput(event: Event): void {
    this.cancelReason.set((event.target as HTMLInputElement).value);
    this.cancelError.set(null);
  }

  loadOrders(): void {
    this.loadingList.set(true);
    this.listError.set(null);

    this.api
      .listBuyerOrders(this.statusFilter() || null)
      .pipe(
        finalize(() => this.loadingList.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (response) => {
          this.orders.set(response.orders);
          const currentId = this.selectedSubOrderId();
          const hasCurrent =
            currentId !== null &&
            response.orders.some((o) => o.subOrderId === currentId);
          const nextId = hasCurrent
            ? currentId
            : (response.orders[0]?.subOrderId ?? null);

          if (nextId) {
            this.selectOrder(nextId);
          } else {
            this.selectedSubOrderId.set(null);
            this.timeline.set(null);
            this.shipment.set(null);
          }
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.listError.set(
            problem?.detail ?? problem?.title ?? this.t('orders.errorFallback'),
          );
        },
      });
  }

  selectOrder(subOrderId: string): void {
    this.selectedSubOrderId.set(subOrderId);
    this.cancelReason.set('');
    this.cancelError.set(null);
    this.cancelSuccess.set(null);
    this.postShipConflict.set(false);
    this.loadTimeline(subOrderId);
  }

  submitCancel(): void {
    const subOrderId = this.selectedSubOrderId();
    const reason = this.cancelReason().trim();
    if (!subOrderId || this.cancelling()) {
      return;
    }

    if (reason.length === 0 || reason.length > 500) {
      this.cancelError.set(this.t('orders.cancelReasonRequired'));
      return;
    }

    this.cancelling.set(true);
    this.cancelError.set(null);
    this.cancelSuccess.set(null);
    this.postShipConflict.set(false);

    this.api
      .cancelOrder(subOrderId, { reason })
      .pipe(
        finalize(() => this.cancelling.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => {
          this.orders.update((items) =>
            items.map((item) =>
              item.subOrderId === res.subOrderId
                ? { ...item, status: res.status, cancelledAt: res.cancelledAt }
                : item,
            ),
          );
          this.cancelSuccess.set(this.t('orders.cancelSuccess'));
          this.cancelReason.set('');
          this.loadTimeline(res.subOrderId);
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          const errorCode = (
            problem as (typeof problem & { code?: string }) | null
          )?.code;
          const isPostShip =
            (err instanceof HttpErrorResponse && err.status === 409) ||
            errorCode === CANNOT_CANCEL_AFTER_SHIPMENT;
          if (isPostShip) {
            this.postShipConflict.set(true);
          }
          this.cancelError.set(
            problem?.detail ?? problem?.title ?? this.t('orders.errorFallback'),
          );
        },
      });
  }

  private loadTimeline(subOrderId: string): void {
    this.loadingTimeline.set(true);
    this.timelineError.set(null);
    this.shipment.set(null);

    this.api
      .getOrderTimeline(subOrderId)
      .pipe(
        finalize(() => this.loadingTimeline.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (response) => {
          this.timeline.set(response);
          const shipmentId = extractShipmentId(response.entries);
          if (shipmentId) {
            this.loadShipment(shipmentId);
          }
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.timelineError.set(
            problem?.detail ?? problem?.title ?? this.t('orders.errorFallback'),
          );
        },
      });
  }

  private loadShipment(shipmentId: string): void {
    this.loadingShipment.set(true);
    this.api
      .trackShipment(shipmentId)
      .pipe(
        finalize(() => this.loadingShipment.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (tracking) => this.shipment.set(tracking),
        error: () => this.shipment.set(null),
      });
  }
}
