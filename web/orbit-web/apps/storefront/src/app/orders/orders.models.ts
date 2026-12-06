export type SubOrderStatus =
  | 'PendingConfirmation'
  | 'Confirmed'
  | 'Packed'
  | 'Shipped'
  | 'Delivered'
  | 'Completed'
  | 'Cancelled'
  | (string & {});

export interface BuyerOrderSummary {
  readonly subOrderId: string;
  readonly orderGroupId: string;
  readonly storeId: string;
  readonly status: SubOrderStatus;
  readonly subtotalMinorUnits: number;
  readonly shippingFeeMinorUnits: number;
  readonly totalMinorUnits: number;
  readonly currencyCode: string;
  readonly activeLineCount: number;
  readonly totalItemQuantity: number;
  readonly placedAt: string;
  readonly confirmedAt: string | null;
  readonly packedAt: string | null;
  readonly shippedAt: string | null;
  readonly deliveredAt: string | null;
  readonly cancelledAt: string | null;
}

export interface ListBuyerOrdersResponse {
  readonly buyerId: string;
  readonly orders: readonly BuyerOrderSummary[];
}

export interface OrderTimelineEntry {
  readonly milestone: string;
  readonly occurredAt: string;
  readonly details: string | null;
}

export interface GetOrderTimelineResponse {
  readonly subOrderId: string;
  readonly orderGroupId: string;
  readonly buyerId: string;
  readonly storeId: string;
  readonly currentStatus: SubOrderStatus;
  readonly returnWindowClosesAt: string | null;
  readonly entries: readonly OrderTimelineEntry[];
}

export interface CancelOrderRequest {
  readonly reason: string;
}

export interface CancelOrderResponse {
  readonly subOrderId: string;
  readonly orderGroupId: string;
  readonly storeId: string;
  readonly status: SubOrderStatus;
  readonly refundableMinorUnits: number;
  readonly currencyCode: string;
  readonly reason: string;
  readonly cancelledAt: string;
}

export interface TrackShipmentEventItem {
  readonly externalEventId: string;
  readonly reportedStatus: string;
  readonly location: string | null;
  readonly description: string | null;
  readonly occurredAt: string;
  readonly recordedAt: string;
}

export interface TrackShipmentResponse {
  readonly shipmentId: string;
  readonly subOrderId: string;
  readonly storeId: string;
  readonly direction: string;
  readonly status: string;
  readonly carrierCode: string;
  readonly trackingNumber: string;
  readonly createdAt: string;
  readonly updatedAt: string;
  readonly deliveredAt: string | null;
  readonly failedAt: string | null;
  readonly events: readonly TrackShipmentEventItem[];
}

const SHIPMENT_DETAIL_PATTERN = /^ShipmentId:([0-9a-f-]+)$/i;

export function canCancelSubOrder(status: string | null | undefined): boolean {
  return status === 'PendingConfirmation' || status === 'Confirmed';
}

export function shouldShowReturnGuidance(
  status: string | null | undefined,
): boolean {
  return status === 'Shipped' || status === 'Delivered';
}

export function extractShipmentId(
  entries: readonly OrderTimelineEntry[],
): string | null {
  for (const entry of entries) {
    if (!entry.details) {
      continue;
    }
    const match = SHIPMENT_DETAIL_PATTERN.exec(entry.details.trim());
    if (match?.[1]) {
      return match[1];
    }
  }
  return null;
}
